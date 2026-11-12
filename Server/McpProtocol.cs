using System;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AI.Assistant
{
    /// <summary>
    /// MCP protocol constants and helpers for the latest revision (2026-07-28)
    /// while staying backward compatible with every earlier revision
    /// (2024-11-05, 2025-03-26, 2025-06-18, 2025-11-25).
    ///
    /// Highlights of the 2026-07-28 revision implemented here:
    ///  - stateless requests: protocol version + client capabilities travel in
    ///    request <c>_meta</c> (no initialize/handshake required);
    ///  - <c>server/discover</c> RPC for capability/version discovery;
    ///  - mandatory <c>resultType</c> on every result;
    ///  - <c>ttlMs</c>/<c>cacheScope</c> on cacheable list/read results;
    ///  - <c>io.modelcontextprotocol/serverInfo</c> echoed in result <c>_meta</c>;
    ///  - new reserved error codes (-32020 header mismatch, -32021 missing client
    ///    capability, -32022 unsupported protocol version);
    ///  - Multi Round-Trip Requests (MRTR) with <c>InputRequiredResult</c>;
    ///  - <c>subscriptions/listen</c> stream tagging notifications with a
    ///    subscription id.
    /// </summary>
    public static class McpProtocol
    {
        /// <summary>Newest protocol revision this server implements.</summary>
        public const string LatestVersion = "2026-07-28";

        /// <summary>Every revision this server can speak, newest first.</summary>
        public static readonly string[] SupportedVersions =
        {
            "2026-07-28", "2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05"
        };

        // ---- reserved _meta keys (reverse-DNS io.modelcontextprotocol/ prefix) ----
        public const string MetaProtocolVersion = "io.modelcontextprotocol/protocolVersion";
        public const string MetaClientCapabilities = "io.modelcontextprotocol/clientCapabilities";
        public const string MetaClientInfo = "io.modelcontextprotocol/clientInfo";
        public const string MetaServerInfo = "io.modelcontextprotocol/serverInfo";
        public const string MetaLogLevel = "io.modelcontextprotocol/logLevel";
        public const string MetaSubscriptionId = "io.modelcontextprotocol/subscriptionId";
        public const string ProgressToken = "progressToken";

        /// <summary>Extension identifier for the asynchronous Tasks extension.</summary>
        public const string ExtTasks = "io.modelcontextprotocol/tasks";

        // ---- resultType values ----
        public const string ResultComplete = "complete";
        public const string ResultInputRequired = "input_required";
        public const string ResultTask = "task";

        // ---- MCP-specific JSON-RPC error codes (reserved range -32020..-32099) ----
        public const int ErrHeaderMismatch = -32020;
        public const int ErrMissingRequiredClientCapability = -32021;
        public const int ErrUnsupportedProtocolVersion = -32022;

        /// <summary>True when <paramref name="version"/> is one we can negotiate.</summary>
        public static bool IsSupportedVersion(string version)
        {
            if (string.IsNullOrWhiteSpace(version)) return false;
            string v = version.Trim();
            foreach (string s in SupportedVersions)
                if (string.Equals(s, v, StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>Returns the requested version when supported, otherwise the latest.</summary>
        public static string Negotiate(string requested)
        {
            return IsSupportedVersion(requested) ? requested.Trim() : LatestVersion;
        }

        /// <summary>True when the revision is new enough to use the stateless _meta envelope.</summary>
        public static bool IsStateless(string version)
        {
            return CompareVersion(version, "2026-07-28") >= 0;
        }

        /// <summary>True when the revision carries a mandatory <c>resultType</c> on results.</summary>
        public static bool HasResultType(string version)
        {
            return CompareVersion(version, "2026-07-28") >= 0;
        }

        /// <summary>Lexicographic compare of two <c>yyyy-MM-dd</c> protocol revisions.</summary>
        public static int CompareVersion(string a, string b)
        {
            DateTime da, db;
            bool oka = DateTime.TryParseExact((a ?? "").Trim(), "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out da);
            bool okb = DateTime.TryParseExact((b ?? "").Trim(), "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out db);
            if (!oka) da = DateTime.MinValue;
            if (!okb) db = DateTime.MinValue;
            return DateTime.Compare(da, db);
        }

        /// <summary>Server identity (<c>serverInfo</c>), used in initialize, discover and result _meta.</summary>
        public static JObject CreateServerInfo()
        {
            var info = new JObject
            {
                ["name"] = MCPSettings.MCPServerName,
                ["title"] = MCPSettings.MCPServerTitle,
                ["version"] = MCPSettings.MCPVersion,
                ["websiteUrl"] = MCPSettings.MCPWebsiteUrl
            };
            JArray icons = CreateIcons();
            if (icons != null && icons.Count > 0)
                info["icons"] = icons;
            return info;
        }

        /// <summary>Sized icons advertised for the server (empty when no real image is deployed).</summary>
        public static JArray CreateIcons()
        {
            var arr = new JArray();
            try
            {
                string[] candidates =
                {
                    System.IO.Path.Combine(MCPSettings.PluginDir, "icon.png"),
                    System.IO.Path.Combine(MCPSettings.PluginDir, "icon.ico")
                };
                foreach (string path in candidates)
                {
                    if (!System.IO.File.Exists(path)) continue;
                    string mime = path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)
                        ? "image/x-icon" : "image/png";
                    byte[] bytes = System.IO.File.ReadAllBytes(path);
                    arr.Add(new JObject
                    {
                        ["src"] = "data:" + mime + ";base64," + Convert.ToBase64String(bytes),
                        ["mimeType"] = mime,
                        ["sizes"] = new JArray("any")
                    });
                    break;
                }
            }
            catch (Exception ex) { Catch.Log("McpProtocol.CreateIcons", ex); }
            return arr;
        }

        /// <summary>Server capabilities advertised via initialize and server/discover.</summary>
        public static JObject CreateCapabilities()
        {
            return new JObject
            {
                ["tools"] = new JObject { ["listChanged"] = true },
                ["resources"] = new JObject { ["subscribe"] = true, ["listChanged"] = true },
                ["prompts"] = new JObject { ["listChanged"] = true },
                ["completions"] = new JObject(),
                ["logging"] = new JObject(),
                ["extensions"] = new JObject
                {
                    [ExtTasks] = new JObject()
                }
            };
        }

        /// <summary>Natural-language guidance exposed by <c>server/discover</c>.</summary>
        public static string Instructions()
        {
            return "AI Assistant drives Altium Designer: inspect and edit PCB and schematic " +
                   "documents, run DRC, generate footprints, extract BOMs, read datasheets and " +
                   "manage design checkpoints. Prefer the highest-level tool that matches the " +
                   "task, batch edits with eco_apply, and verify each change before moving on.";
        }

        // ------------------------------------------------------------------ request state (MRTR)

        private static readonly byte[] StateKey = CreateStateKey();

        private static byte[] CreateStateKey()
        {
            var key = new byte[32];
            using (var rng = RandomNumberGenerator.Create())
                rng.GetBytes(key);
            return key;
        }

        /// <summary>
        /// Integrity-protects a small JSON payload into an opaque <c>requestState</c> string
        /// (base64url of payload + HMAC-SHA256). Requests MUST treat it as opaque; the server
        /// verifies it before trusting any embedded context.
        /// </summary>
        public static string ProtectState(JObject payload)
        {
            if (payload == null) payload = new JObject();
            payload["exp"] = DateTimeOffset.UtcNow.AddMinutes(15).ToUnixTimeSeconds();
            string json = payload.ToString(Formatting.None);
            byte[] body = Encoding.UTF8.GetBytes(json);
            using (var hmac = new HMACSHA256(StateKey))
            {
                byte[] mac = hmac.ComputeHash(body);
                byte[] blob = new byte[body.Length + mac.Length];
                Buffer.BlockCopy(body, 0, blob, 0, body.Length);
                Buffer.BlockCopy(mac, 0, blob, body.Length, mac.Length);
                return Base64UrlEncode(blob);
            }
        }

        /// <summary>Verifies and decodes a <c>requestState</c>. Returns null when invalid or expired.</summary>
        public static JObject UnprotectState(string state)
        {
            try
            {
                if (string.IsNullOrEmpty(state)) return null;
                byte[] blob = Base64UrlDecode(state);
                if (blob.Length < 33) return null;
                int bodyLen = blob.Length - 32;
                byte[] body = new byte[bodyLen];
                byte[] mac = new byte[32];
                Buffer.BlockCopy(blob, 0, body, 0, bodyLen);
                Buffer.BlockCopy(blob, bodyLen, mac, 0, 32);
                using (var hmac = new HMACSHA256(StateKey))
                {
                    byte[] expected = hmac.ComputeHash(body);
                    if (!ConstantTimeEquals(expected, mac)) return null;
                }
                JObject payload = JObject.Parse(Encoding.UTF8.GetString(body));
                JToken exp = payload["exp"];
                if (exp != null)
                {
                    long expUnix = exp.Value<long>();
                    if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() > expUnix)
                        return null;
                }
                return payload;
            }
            catch (Exception ex)
            {
                Catch.Log("McpProtocol.UnprotectState", ex);
                return null;
            }
        }

        private static bool ConstantTimeEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++)
                diff |= a[i] ^ b[i];
            return diff == 0;
        }

        private static string Base64UrlEncode(byte[] data)
        {
            return Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        private static byte[] Base64UrlDecode(string value)
        {
            string s = value.Replace('-', '+').Replace('_', '/');
            switch (s.Length % 4)
            {
                case 2: s += "=="; break;
                case 3: s += "="; break;
            }
            return Convert.FromBase64String(s);
        }
    }
}
