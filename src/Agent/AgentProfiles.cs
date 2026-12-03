using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AI.Assistant.Controls;
using Newtonsoft.Json;

namespace AI.Assistant
{
    public class AgentProfile
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Type { get; set; }
        public string Base { get; set; }
        public string Key { get; set; }
        public string Model { get; set; }

        /// <summary>Google OAuth Client ID (Desktop app) used for "Sign in with Google".</summary>
        public string OAuthClientId { get; set; }
        /// <summary>Google OAuth Client Secret (Desktop app) used for "Sign in with Google".</summary>
        public string OAuthClientSecret { get; set; }
        /// <summary>Google Cloud project used for OAuth quota and billing.</summary>
        public string OAuthProjectId { get; set; }
        /// <summary>Google OAuth access token (cached; refreshed via <see cref="OAuthRefreshToken"/>).</summary>
        public string OAuthAccessToken { get; set; }
        /// <summary>Google OAuth refresh token, kept so the user signs in only once.</summary>
        public string OAuthRefreshToken { get; set; }
        /// <summary>UTC expiry of <see cref="OAuthAccessToken"/>.</summary>
        public DateTime OAuthAccessTokenExpiry { get; set; }

        /// <summary>True when the profile was connected through the Google OAuth flow.</summary>
        public bool HasOAuth => !string.IsNullOrEmpty(OAuthRefreshToken);

        /// <summary>True when the base URL points at a local LLM server (Ollama/LM Studio/llama.cpp).</summary>
        public static bool IsLocalUrl(string baseUrl)
        {
            if (string.IsNullOrEmpty(baseUrl)) return false;
            return baseUrl.IndexOf("localhost", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   baseUrl.IndexOf("127.0.0.1", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    /// <summary>A known model provider that can be connected from the "Connect API keys" dialog.</summary>
    public sealed class KnownProvider
    {
        public string Id { get; set; }
        public string Name { get; set; }
        /// <summary>"openai" (OpenAI-compatible), "anthropic" or "local".</summary>
        public string Type { get; set; }
        public string Base { get; set; }
        public string Model { get; set; }
        /// <summary>Remote providers need an API key; local servers (Ollama/LM Studio/llama.cpp) do not.</summary>
        public bool RequiresKey { get; set; }
        /// <summary>Where to obtain the API key, shown in the dialog.</summary>
        public string KeyHint { get; set; }
    }

    /// <summary>Catalog of well-known model providers offered by the "Connect API keys" dialog.</summary>
    public static class KnownProviders
    {
        public static readonly List<KnownProvider> All = new List<KnownProvider>
        {
            new KnownProvider
            {
                Id = "opencode-zen", Name = "OpenCode Zen", Type = "openai",
                Base = "https://opencode.ai/zen/v1", Model = "big-pickle", RequiresKey = true,
                KeyHint = "Get a key at https://opencode.ai/auth"
            },
            new KnownProvider
            {
                Id = "opencode-go", Name = "OpenCode Go", Type = "openai",
                Base = "https://opencode.ai/zen/go/v1", Model = "deepseek-v4-flash", RequiresKey = true,
                KeyHint = "Get a key at https://opencode.ai/auth"
            },
            new KnownProvider
            {
                Id = "openai", Name = "OpenAI", Type = "openai",
                Base = "https://api.openai.com/v1", Model = "gpt-4o-mini", RequiresKey = true,
                KeyHint = "Get a key at https://platform.openai.com/api-keys"
            },
            new KnownProvider
            {
                Id = "claude", Name = "Anthropic", Type = "anthropic",
                Base = "https://api.anthropic.com", Model = "claude-sonnet-4-20250514", RequiresKey = true,
                KeyHint = "Get a key at https://console.anthropic.com"
            },
            new KnownProvider
            {
                Id = "deepseek", Name = "DeepSeek", Type = "openai",
                Base = "https://api.deepseek.com/v1", Model = "deepseek-chat", RequiresKey = true,
                KeyHint = "Get a key at https://platform.deepseek.com/api_keys"
            },
            new KnownProvider
            {
                Id = "groq", Name = "Groq", Type = "openai",
                Base = "https://api.groq.com/openai/v1", Model = "llama-3.3-70b-versatile", RequiresKey = true,
                KeyHint = "Get a key at https://console.groq.com/keys"
            },
            new KnownProvider
            {
                Id = "mistral", Name = "Mistral AI", Type = "openai",
                Base = "https://api.mistral.ai/v1", Model = "mistral-large-latest", RequiresKey = true,
                KeyHint = "Get a key at https://console.mistral.ai"
            },
            new KnownProvider
            {
                Id = "together", Name = "Together AI", Type = "openai",
                Base = "https://api.together.xyz/v1", Model = "meta-llama/Llama-3.3-70B-Instruct-Turbo", RequiresKey = true,
                KeyHint = "Get a key at https://api.together.ai/settings/api-keys"
            },
            new KnownProvider
            {
                Id = "ollama", Name = "Ollama", Type = "local",
                Base = "http://localhost:11434/v1", Model = "llama3.2", RequiresKey = false,
                KeyHint = "No API key required"
            },
            new KnownProvider
            {
                Id = "lmstudio", Name = "LM Studio", Type = "local",
                Base = "http://localhost:1234/v1", Model = "default", RequiresKey = false,
                KeyHint = "No API key required"
            },
            new KnownProvider
            {
                Id = "llama-cpp", Name = "llama.cpp", Type = "local",
                Base = "http://localhost:8080/v1", Model = "qwen2.5-coder", RequiresKey = false,
                KeyHint = "No API key required"
            }
        };
    }

    public sealed class AgentConversation
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public List<ChatMessage> Messages { get; set; } = new List<ChatMessage>();
        public List<SessionMessageInfo> DisplayMessages { get; set; } = new List<SessionMessageInfo>();
        /// <summary>Serializes runs against this conversation so two concurrent prompts
        /// (double submit, MCP + panel) cannot interleave messages or issue parallel LLM calls.</summary>
        [JsonIgnore]
        public SemaphoreSlim RunLock { get; } = new SemaphoreSlim(1, 1);
        [JsonIgnore]
        public List<ChatMessage> SavedMessages { get; set; } = new List<ChatMessage>();
    }

    public sealed class AgentManager : IAgentProviderSource, IAgentSessionSource, IAgentModelSource
    {
        private readonly List<AgentProfile> _profiles = new List<AgentProfile>();
        private readonly List<AgentConversation> _conversations = new List<AgentConversation>();
        private readonly string _configPath;
        private readonly string _statePath;
        private readonly string _sessionsPath;
        private string _activeId;
        private string _activeSessionId;
        private DateTime _configWriteTime;
        private readonly object _profilesLock = new object();
        private readonly object _sessionsLock = new object();

        /// <summary>Creates the agent manager, loading profiles from the plugin data dir.</summary>
        public AgentManager()
        {
            string stateDir = MCPSettings.DataDir;
            if (!Directory.Exists(stateDir))
                Directory.CreateDirectory(stateDir);
            _configPath = Path.Combine(stateDir, "agents.json");
            _statePath = Path.Combine(stateDir, "active_agent.txt");
            _sessionsPath = Path.Combine(stateDir, "sessions.json");
            Load();
            LoadSessions();
        }

        public AgentProfile Active
        {
            get
            {
                RefreshFromDisk();
                lock (_profilesLock)
                {
                    foreach (var p in _profiles)
                        if (p.Id == _activeId)
                            return p;
                    return _profiles.Count > 0 ? _profiles[0] : null;
                }
            }
        }

        public string ActiveAgentId => Active?.Id;
        public string ActiveAgentName => Active?.Name ?? "";

        public string ActiveModel => Active?.Model ?? "";

        public Task<List<string>> ListModelsAsync(string agentId)
        {
            AgentProfile profile;
            lock (_profilesLock) profile = _profiles.FirstOrDefault(p => p.Id == agentId);
            if (profile == null) throw new InvalidOperationException("Provider is no longer connected.");
            return LLMClient.ListModelsAsync(profile);
        }

        public void SelectModel(string agentId, string model)
        {
            if (string.IsNullOrWhiteSpace(model)) return;
            lock (_profilesLock)
            {
                var profile = _profiles.FirstOrDefault(p => p.Id == agentId);
                if (profile == null) return;
                profile.Model = model;
                Persist();
            }
        }

        public IList<AgentProfileInfo> Agents
        {
            get
            {
                RefreshFromDisk();
                lock (_profilesLock)
                {
                    var list = new List<AgentProfileInfo>();
                    foreach (var p in _profiles)
                        list.Add(new AgentProfileInfo { Id = p.Id, Name = p.Name });
                    return list;
                }
            }
        }

        public string ConfigPath => _configPath;

        public List<AgentProfile> GetProfiles()
        {
            RefreshFromDisk();
            lock (_profilesLock)
                return new List<AgentProfile>(_profiles);
        }

        public void SaveProfiles(List<AgentProfile> profiles)
        {
            lock (_profilesLock)
            {
                _profiles.Clear();
                _profiles.AddRange(profiles);
                Persist();
            }
        }

        /// <summary>
        /// Rebuilds the profiles from the known-provider catalog using the given API keys.
        /// A provider is connected only when explicitly included in the supplied dictionaries
        /// and its key is non-empty (remote) or it needs no key (local),
        /// or when it carries OAuth tokens (<paramref name="oauth"/>). Custom profiles that are
        /// not part of the catalog are preserved. Keys/tokens are persisted to agents.json and
        /// used for all subsequent LLM requests.
        /// </summary>
        public void ApplyApiKeys(IDictionary<string, string> keys, IDictionary<string, GoogleOAuthTokens> oauth = null)
        {
            lock (_profilesLock)
            {
                var catalogIds = new HashSet<string>(KnownProviders.All.Select(p => p.Id), StringComparer.OrdinalIgnoreCase);
                var previous = _profiles.Where(p => catalogIds.Contains(p.Id)).GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
                _profiles.RemoveAll(p => catalogIds.Contains(p.Id));

                foreach (var p in KnownProviders.All)
                {
                    if ((keys == null || !keys.ContainsKey(p.Id)) &&
                        (oauth == null || !oauth.ContainsKey(p.Id)))
                        continue;
                    string key = keys != null && keys.TryGetValue(p.Id, out string k)
                        ? (k ?? "").Trim()
                        : "";
                    GoogleOAuthTokens tok = oauth != null && oauth.TryGetValue(p.Id, out GoogleOAuthTokens t)
                        ? t
                        : null;
                    bool hasOAuth = tok != null && !string.IsNullOrEmpty(tok.RefreshToken);
                    if (p.RequiresKey && string.IsNullOrEmpty(key) && !hasOAuth)
                        continue;
                    AgentProfile profile;
                    if (!previous.TryGetValue(p.Id, out profile))
                        profile = new AgentProfile { Id = p.Id, Name = p.Name, Type = p.Type, Base = p.Base, Model = p.Model };
                    profile.Key = key;
                    profile.OAuthClientId = profile.OAuthClientSecret = profile.OAuthAccessToken = profile.OAuthRefreshToken = null;
                    profile.OAuthProjectId = null;
                    if (hasOAuth)
                    {
                        profile.OAuthClientId = tok.ClientId;
                        profile.OAuthClientSecret = tok.ClientSecret;
                        profile.OAuthProjectId = tok.ProjectId;
                        profile.OAuthAccessToken = tok.AccessToken;
                        profile.OAuthRefreshToken = tok.RefreshToken;
                        profile.OAuthAccessTokenExpiry = tok.ExpiresUtc;
                    }
                    _profiles.Add(profile);
                }
                Persist();
            }
        }

        /// <summary>Persists a single (possibly token-refreshed) profile back to agents.json.</summary>
        public void PersistProfile(AgentProfile updated)
        {
            lock (_profilesLock)
            {
                for (int i = 0; i < _profiles.Count; i++)
                {
                    if (_profiles[i].Id == updated.Id)
                    {
                        _profiles[i] = updated;
                        Persist();
                        return;
                    }
                }
            }
        }

        private void Persist()
        {
            try { File.WriteAllText(_configPath, JsonConvert.SerializeObject(_profiles, Formatting.Indented)); } catch (Exception ex) { Catch.Log(ex); }
            _configWriteTime = SafeGetWriteTime();
            bool found = _profiles.Exists(p => p.Id == _activeId);
            if (!found && _profiles.Count > 0)
                _activeId = _profiles[0].Id;
            try { File.WriteAllText(_statePath, _activeId ?? ""); } catch (Exception ex) { Catch.Log(ex); }
        }

        public void SelectAgent(string id)
        {
            lock (_profilesLock)
            {
                foreach (var p in _profiles)
                {
                    if (p.Id == id)
                    {
                        _activeId = id;
                        try { File.WriteAllText(_statePath, id); } catch (Exception ex) { Catch.Log(ex); }
                        return;
                    }
                }
            }
        }

        public async Task RunAgentAsync(string prompt, Func<string, Task> output, CancellationToken ct, List<ChatAttachment> attachments = null)
        {
            var conv = GetOrCreateActiveConversation();
            await conv.RunLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                AgentStatus.Begin();
                try { await AgentEngine.RunAsync(conv.Messages, prompt, output, ct, conv.Id, attachments); }
                finally { AgentStatus.End(); }
            }
            finally
            {
                lock (_sessionsLock)
                {
                    conv.SavedMessages = conv.Messages.ToList();
                    PersistSessions();
                }
                conv.RunLock.Release();
            }
        }

        public IList<AgentSessionInfo> Sessions
        {
            get
            {
                lock (_sessionsLock)
                {
                    var list = new List<AgentSessionInfo>();
                    foreach (var c in _conversations)
                        list.Add(new AgentSessionInfo { Id = c.Id, Name = c.Name, Messages = new List<SessionMessageInfo>(c.DisplayMessages) });
                    return list;
                }
            }
        }

        public string ActiveSessionId => _activeSessionId;

        public AgentSessionInfo CreateSession()
        {
            lock (_sessionsLock)
            {
                var conv = new AgentConversation
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Name = "Session " + (_conversations.Count + 1)
                };
                _conversations.Add(conv);
                _activeSessionId = conv.Id;
                PersistSessions();
                return new AgentSessionInfo { Id = conv.Id, Name = conv.Name };
            }
        }

        public void ActivateSession(string id)
        {
            lock (_sessionsLock)
            {
                foreach (var c in _conversations)
                    if (c.Id == id)
                    {
                        _activeSessionId = id;
                        PersistSessions();
                        break;
                    }
            }
        }

        public void CloseSession(string id)
        {
            lock (_sessionsLock)
            {
                int idx = _conversations.FindIndex(c => c.Id == id);
                if (idx < 0) return;
                _conversations.RemoveAt(idx);
                if (_activeSessionId == id)
                {
                    _activeSessionId = _conversations.Count > 0
                        ? _conversations[Math.Max(0, Math.Min(idx, _conversations.Count - 1))].Id
                        : null;
                }
                PersistSessions();
            }
        }

        public void ResetSession(string id)
        {
            lock (_sessionsLock)
            {
                var c = _conversations.Find(x => x.Id == id);
                if (c != null && c.RunLock.Wait(0))
                {
                    try
                    {
                        c.Messages.Clear();
                        c.SavedMessages.Clear();
                        c.DisplayMessages.Clear();
                        PersistSessions();
                    }
                    finally { c.RunLock.Release(); }
                }
            }
        }

        private sealed class SessionStore
        {
            public string ActiveSessionId { get; set; }
            public List<AgentConversation> Conversations { get; set; }
        }

        private void LoadSessions()
        {
            try
            {
                if (!File.Exists(_sessionsPath)) return;
                var store = JsonConvert.DeserializeObject<SessionStore>(File.ReadAllText(_sessionsPath));
                if (store?.Conversations == null) return;
                foreach (var c in store.Conversations)
                {
                    if (c == null || string.IsNullOrEmpty(c.Id) || _conversations.Exists(x => x.Id == c.Id)) continue;
                    if (c.Messages == null) c.Messages = new List<ChatMessage>();
                    c.SavedMessages = c.Messages.ToList();
                    if (c.DisplayMessages == null) c.DisplayMessages = new List<SessionMessageInfo>();
                    _conversations.Add(c);
                }
                _activeSessionId = _conversations.Exists(c => c.Id == store.ActiveSessionId)
                    ? store.ActiveSessionId : _conversations.FirstOrDefault()?.Id;
            }
            catch (Exception ex) { Catch.Log(ex); }
        }

        private void PersistSessions()
        {
            try
            {
                string json = JsonConvert.SerializeObject(new SessionStore
                {
                    ActiveSessionId = _activeSessionId,
                    Conversations = _conversations.Select(c => new AgentConversation
                    {
                        Id = c.Id, Name = c.Name, Messages = c.SavedMessages,
                        DisplayMessages = c.DisplayMessages
                    }).ToList()
                }, Formatting.Indented);
                string temp = _sessionsPath + ".tmp";
                File.WriteAllText(temp, json);
                if (File.Exists(_sessionsPath)) File.Replace(temp, _sessionsPath, null);
                else File.Move(temp, _sessionsPath);
            }
            catch (Exception ex) { Catch.Log(ex); }
        }

        public void SaveSessionDisplay(string id, string name, List<SessionMessageInfo> messages)
        {
            lock (_sessionsLock)
            {
                var c = _conversations.Find(x => x.Id == id);
                if (c == null) return;
                c.Name = name;
                c.DisplayMessages = messages ?? new List<SessionMessageInfo>();
                PersistSessions();
            }
        }

        public AgentConversation GetOrCreateActiveConversation()
        {
            lock (_sessionsLock)
            {
                var c = _conversations.Find(x => x.Id == _activeSessionId);
                if (c == null)
                {
                    c = new AgentConversation
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        Name = "Session " + (_conversations.Count + 1)
                    };
                    _conversations.Add(c);
                    _activeSessionId = c.Id;
                }
                return c;
            }
        }

        private DateTime SafeGetWriteTime()
        {
            try { return File.GetLastWriteTime(_configPath); } catch { return DateTime.MinValue; }
        }

        private void RefreshFromDisk()
        {
            DateTime now = SafeGetWriteTime();
            if (now == _configWriteTime) return;
            lock (_profilesLock)
            {
                try
                {
                    if (!File.Exists(_configPath)) return;
                    var loaded = JsonConvert.DeserializeObject<List<AgentProfile>>(File.ReadAllText(_configPath));
                    if (loaded == null) return;
                    _profiles.Clear();
                    _profiles.AddRange(loaded);
                    _configWriteTime = now;
                    bool found = _profiles.Exists(p => p.Id == _activeId);
                    if (!found && _profiles.Count > 0)
                        _activeId = _profiles[0].Id;
                }
                catch (Exception ex) { Catch.Log(ex); }
            }
        }

        private void Load()
        {
            if (!File.Exists(_configPath))
            {
                // Seed from the agents.json deployed next to the DLL, when present.
                string deployed = null;
                try
                {
                    string pluginDir = Path.GetDirectoryName(typeof(AgentManager).Assembly.Location);
                    if (!string.IsNullOrEmpty(pluginDir))
                    {
                        string candidate = Path.Combine(pluginDir, "agents.json");
                        if (File.Exists(candidate))
                            deployed = File.ReadAllText(candidate);
                    }
                }
                catch (Exception ex) { Catch.Log(ex); }

                if (deployed != null)
                {
                    try
                    {
                        var seeded = JsonConvert.DeserializeObject<List<AgentProfile>>(deployed);
                        if (seeded != null && seeded.Count > 0)
                            _profiles.AddRange(seeded);
                    }
                    catch (Exception ex) { Catch.Log(ex); }
                }
                if (_profiles.Count == 0)
                    _profiles.AddRange(CreateDefaults());
                try { File.WriteAllText(_configPath, JsonConvert.SerializeObject(_profiles, Formatting.Indented)); } catch (Exception ex) { Catch.Log(ex); }
            }
            else
            {
                try
                {
                    _profiles.AddRange(JsonConvert.DeserializeObject<List<AgentProfile>>(File.ReadAllText(_configPath)));
                }
                catch
                {
                    _profiles.AddRange(CreateDefaults());
                }
            }

            if (_profiles.Count == 0)
                _profiles.AddRange(CreateDefaults());

            _activeId = null;
            try
            {
                if (File.Exists(_statePath))
                {
                    string id = File.ReadAllText(_statePath).Trim();
                    foreach (var p in _profiles)
                        if (p.Id == id)
                            _activeId = id;
                }
            }
            catch (Exception ex) { Catch.Log(ex); }

            if (_activeId == null && _profiles.Count > 0)
                _activeId = _profiles[0].Id;

            _configWriteTime = SafeGetWriteTime();
        }

        /// <summary>
        /// Fresh installs start with no models connected - the user explicitly connects the
        /// providers they want via "Connect API keys..." (or adds a custom profile in Settings).
        /// </summary>
        private List<AgentProfile> CreateDefaults()
        {
            return new List<AgentProfile>();
        }
    }
}
