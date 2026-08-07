using System;
using System.Collections.Generic;
using System.IO;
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

        /// <summary>True when the base URL points at a local LLM server (Ollama/LM Studio/llama.cpp).</summary>
        public static bool IsLocalUrl(string baseUrl)
        {
            if (string.IsNullOrEmpty(baseUrl)) return false;
            return baseUrl.IndexOf("localhost", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   baseUrl.IndexOf("127.0.0.1", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    public sealed class AgentConversation
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public List<ChatMessage> Messages { get; set; } = new List<ChatMessage>();
    }

    public sealed class AgentManager : IAgentProviderSource, IAgentSessionSource
    {
        private readonly List<AgentProfile> _profiles = new List<AgentProfile>();
        private readonly List<AgentConversation> _conversations = new List<AgentConversation>();
        private readonly string _configPath;
        private readonly string _statePath;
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
            Load();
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
                try { File.WriteAllText(_configPath, JsonConvert.SerializeObject(_profiles, Formatting.Indented)); } catch (Exception ex) { Catch.Log(ex); }
                _configWriteTime = SafeGetWriteTime();
                bool found = _profiles.Exists(p => p.Id == _activeId);
                if (!found && _profiles.Count > 0)
                    _activeId = _profiles[0].Id;
                try { File.WriteAllText(_statePath, _activeId ?? ""); } catch (Exception ex) { Catch.Log(ex); }
            }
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

        public async Task RunAgentAsync(string prompt, Func<string, Task> output, CancellationToken ct)
        {
            var conv = GetOrCreateActiveConversation();
            await AgentEngine.RunAsync(conv.Messages, prompt, output, ct);
        }

        public IList<AgentSessionInfo> Sessions
        {
            get
            {
                lock (_sessionsLock)
                {
                    var list = new List<AgentSessionInfo>();
                    foreach (var c in _conversations)
                        list.Add(new AgentSessionInfo { Id = c.Id, Name = c.Name });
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
                return new AgentSessionInfo { Id = conv.Id, Name = conv.Name };
            }
        }

        public void ActivateSession(string id)
        {
            lock (_sessionsLock)
            {
                foreach (var c in _conversations)
                    if (c.Id == id)
                        _activeSessionId = id;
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
            }
        }

        public void ResetSession(string id)
        {
            lock (_sessionsLock)
            {
                var c = _conversations.Find(x => x.Id == id);
                c?.Messages.Clear();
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

        private List<AgentProfile> CreateDefaults()
        {
            return new List<AgentProfile>
            {
                new AgentProfile
                {
                    Id = "opencode",
                    Name = "OpenCode Zen (big-pickle)",
                    Type = "openai",
                    Base = "https://opencode.ai/zen/v1",
                    Key = MCPSettings.LLMApiKey,
                    Model = "big-pickle"
                },
                new AgentProfile
                {
                    Id = "opencode-deepseek-v4-flash",
                    Name = "OpenCode DeepSeek V4 Flash",
                    Type = "openai",
                    Base = "https://opencode.ai/zen/go/v1",
                    Key = MCPSettings.LLMApiKey,
                    Model = "deepseek-v4-flash"
                },
                new AgentProfile
                {
                    Id = "openai",
                    Name = "OpenAI gpt-4o-mini",
                    Type = "openai",
                    Base = "https://api.openai.com/v1",
                    Key = MCPSettings.LLMApiKey,
                    Model = "gpt-4o-mini"
                },
                new AgentProfile
                {
                    Id = "claude",
                    Name = "Claude Sonnet",
                    Type = "anthropic",
                    Base = "https://api.anthropic.com",
                    Key = "",
                    Model = "claude-sonnet-4-20250514"
                },
                new AgentProfile
                {
                    Id = "deepseek",
                    Name = "DeepSeek",
                    Type = "openai",
                    Base = "https://api.deepseek.com/v1",
                    Key = "",
                    Model = "deepseek-chat"
                },
                new AgentProfile
                {
                    Id = "qwen-coder",
                    Name = "llama.cpp Qwen2.5-Coder-3B (local)",
                    Type = "openai",
                    Base = "http://localhost:8080/v1",
                    Key = "",
                    Model = "qwen2.5-coder"
                }
            };
        }
    }
}
