using System;
using System.Configuration;
using System.IO;

namespace AI.Assistant
{
    public static class MCPSettings
    {
        public static int Port
        {
            get
            {
                int port = 9100;
                string val = ConfigurationManager.AppSettings["MCPServerPort"];
                if (!string.IsNullOrEmpty(val))
                    int.TryParse(val, out port);
                return port;
            }
        }

        /// <summary>Host the HTTP listener binds to. Default "localhost" = loopback
        /// only (safe default). Set to "+" or "0.0.0.0" to expose on the network
        /// (requires an auth token, and the Windows URL ACL must permit it).</summary>
        public static string BindHost
        {
            get
            {
                string val = ConfigurationManager.AppSettings["MCPBindHost"];
                return string.IsNullOrWhiteSpace(val) ? "localhost" : val.Trim();
            }
        }

        /// <summary>Maximum accepted HTTP request body (JSON-RPC) in bytes.</summary>
        public static long MaxBodyBytes
        {
            get
            {
                long n = 8 * 1024 * 1024;
                string val = ConfigurationManager.AppSettings["MCPMaxBodyBytes"];
                if (!string.IsNullOrEmpty(val))
                    long.TryParse(val, out n);
                return n;
            }
        }

        /// <summary>Maximum number of concurrent JSON-RPC requests being processed.</summary>
        public static int MaxConcurrentRequests
        {
            get
            {
                int n = 32;
                string val = ConfigurationManager.AppSettings["MCPMaxConcurrentRequests"];
                if (!string.IsNullOrEmpty(val))
                    int.TryParse(val, out n);
                return n < 1 ? 1 : n;
            }
        }

        /// <summary>
        /// MCP log forwarding level. "none" (default) disables broadcasting log lines
        /// to connected clients; "error"/"info"/"debug" broadcast matching severity
        /// (CAUGHT lines are error, everything else info/debug). Clients can also
        /// enable/disable per-session via the logging/setLevel notification.
        /// </summary>
        public static string MCPLogLevel
        {
            get
            {
                string val = ConfigurationManager.AppSettings["MCPLogLevel"];
                return string.IsNullOrWhiteSpace(val) ? "none" : val.Trim().ToLowerInvariant();
            }
        }

        /// <summary>
        /// Approval policy for destructive agent/MCP tool calls:
        /// "off" (default, no confirmation, current behavior), "ask" (confirm each
        /// destructive call in the panel when it is open; deny when no UI is present)
        /// or "always-deny" (refuse every destructive call).
        /// </summary>
        public static string ApprovalMode
        {
            get
            {
                string val = ConfigurationManager.AppSettings["MCPApprovalMode"];
                if (string.IsNullOrWhiteSpace(val)) return "off";
                string m = val.Trim().ToLowerInvariant();
                if (m == "ask" || m == "always-deny") return m;
                return "off";
            }
        }

        /// <summary>Whether the agent auto-creates a project snapshot before starting a run.</summary>
        public static bool AutoCheckpoint
        {
            get
            {
                string val = ConfigurationManager.AppSettings["MCPAutoCheckpoint"];
                return string.IsNullOrEmpty(val) || val.Equals("true", StringComparison.OrdinalIgnoreCase);
            }
        }

        /// <summary>Whether old agent turns are compressed with an LLM summary instead of raw truncation.</summary>
        public static bool ContextSummary
        {
            get
            {
                string val = ConfigurationManager.AppSettings["MCPContextSummary"];
                return string.IsNullOrEmpty(val) || val.Equals("true", StringComparison.OrdinalIgnoreCase);
            }
        }

        public static bool AutoStart
        {
            get
            {
                string val = ConfigurationManager.AppSettings["MCPAutoStart"];
                return string.IsNullOrEmpty(val) || val.Equals("true", StringComparison.OrdinalIgnoreCase);
            }
        }

        public static bool ServerEnabled
        {
            get
            {
                string val = ConfigurationManager.AppSettings["MCPServerEnabled"];
                return string.IsNullOrEmpty(val) || val.Equals("true", StringComparison.OrdinalIgnoreCase);
            }
        }

        private static string _logPath;

        public static string LogPath
        {
            get
            {
                if (_logPath == null)
                {
                    string dir = DataDir;
                    if (!Directory.Exists(dir))
                        Directory.CreateDirectory(dir);
                    _logPath = Path.Combine(dir, "ai_assistant.log");
                }
                return _logPath;
            }
        }

        /// <summary>Directory containing the plugin DLL. Read-only plugin content
        /// (skills, system_prompt.md, altium_context.md, concise_answers.md) is loaded from here.</summary>
        public static string PluginDir
        {
            get
            {
                try
                {
                    string dir = Path.GetDirectoryName(typeof(MCPSettings).Assembly.Location);
                    if (!string.IsNullOrEmpty(dir)) return dir;
                }
                catch (Exception ex) { Catch.Log(ex); }
                return AppDomain.CurrentDomain.BaseDirectory;
            }
        }

        private static string _dataDir;
        private static readonly object _dataDirLock = new object();

        /// <summary>
        /// Writable directory for plugin state (agents.json, active_agent.txt, memory.md,
        /// docs/cache). Always MyDocuments\AltiumMCP in the user's profile - no files are
        /// ever created next to the plugin DLL or under ProgramData.
        /// </summary>
        public static string DataDir
        {
            get
            {
                if (_dataDir == null)
                {
                    lock (_dataDirLock)
                    {
                        if (_dataDir == null)
                            _dataDir = ResolveDataDir();
                    }
                }
                return _dataDir;
            }
        }

        private static string ResolveDataDir()
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AltiumMCP");
            try { Directory.CreateDirectory(dir); } catch (Exception ex) { Catch.Log(ex); }
            return dir;
        }

        public static string DocsDir
        {
            get
            {
                string dir = Path.Combine(DataDir, "docs");
                if (!Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static string LLMApiBase
        {
            get
            {
                string val = ConfigurationManager.AppSettings["LLMApiBase"];
                return string.IsNullOrEmpty(val) ? "https://api.openai.com/v1" : val;
            }
        }

        public static string LLMApiKey
        {
            get
            {
                string val = ConfigurationManager.AppSettings["LLMApiKey"];
                return val ?? "";
            }
        }

        public static string LLMModel
        {
            get
            {
                string val = ConfigurationManager.AppSettings["LLMModel"];
                return string.IsNullOrEmpty(val) ? "gpt-4o-mini" : val;
            }
        }

        /// <summary>
        /// Optional bearer token. When set, external MCP clients must send it via
        /// "Authorization: Bearer &lt;token&gt;" or the "X-Mcp-Token" header.
        /// The in-panel agent is exempt (it calls handlers in-process).
        /// </summary>
        public static string AuthToken
        {
            get
            {
                string val = ConfigurationManager.AppSettings["MCPAuthToken"];
                return val ?? "";
            }
        }

        /// <summary>Directory with agent skill files (*.md), deployed next to the plugin.</summary>
        public static string SkillsDir
        {
            get
            {
                return Path.Combine(PluginDir, "Skills");
            }
        }

        /// <summary>Directory for cached web/PDF downloads (datasheets).</summary>
        public static string CacheDir
        {
            get
            {
                string dir = Path.Combine(DataDir, "cache");
                if (!Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                return dir;
            }
        }

        /// <summary>
        /// Optional policy for destructive-tool approval over MCP: "true" (default)
        /// asks the MCP client via MRTR elicitation when the client declares the
        /// elicitation capability, falling back to the panel; "false" always uses
        /// the panel/broker. Only relevant when MCPApprovalMode is "ask".
        /// </summary>
        public static bool ApprovalElicitation
        {
            get
            {
                string val = ConfigurationManager.AppSettings["MCPApprovalElicitation"];
                return string.IsNullOrEmpty(val) || val.Equals("true", StringComparison.OrdinalIgnoreCase);
            }
        }

        /// <summary>
        /// Tools/calls that may be dispatched through the io.modelcontextprotocol/tasks
        /// extension (polled asynchronously) when the client opts in. "true" (default)
        /// enables it for the long-running tools registered by the tool generator.
        /// </summary>
        public static bool TaskToolsEnabled
        {
            get
            {
                string val = ConfigurationManager.AppSettings["MCPTaskTools"];
                return string.IsNullOrEmpty(val) || val.Equals("true", StringComparison.OrdinalIgnoreCase);
            }
        }

        public const string MCPServerName = "aia-altium";
        public const string MCPServerTitle = "AI Assistant for Altium Designer";
        public const string MCPVersion = "3.0.0";
        public const string MCPWebsiteUrl = "https://github.com/levinkop/altium-ai-assistant";

        /// <summary>Newest protocol revision this build implements (used by discovery).</summary>
        public const string ProtocolVersion = McpProtocol.LatestVersion;
    }
}
