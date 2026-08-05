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

        public static string LogPath
        {
            get
            {
                string dir = Path.Combine(Path.GetTempPath(), "AI Assistant");
                if (!Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                return Path.Combine(dir, "ai_assistant.log");
            }
        }

        /// <summary>Directory containing the plugin DLL. Read-only plugin content
        /// (skills, system_prompt.md, altium_context.md) is loaded from here.</summary>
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
        /// docs/cache). Prefers the plugin folder (next to the DLL); when the user has no
        /// write access there (e.g. ProgramData\Altium\&lt;GUID&gt;\Extensions), falls back to
        /// %LOCALAPPDATA%\AI Assistant so the plugin keeps working.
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
            if (IsWritable(PluginDir))
                return PluginDir;
            string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AI Assistant");
            try { Directory.CreateDirectory(local); } catch (Exception ex) { Catch.Log(ex); }
            return local;
        }

        private static bool IsWritable(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                string probe = Path.Combine(dir, ".wtest_" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "test");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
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
                string dir = Path.Combine(PluginDir, "Skills");
                if (!Directory.Exists(dir))
                {
                    try { Directory.CreateDirectory(dir); } catch (Exception ex) { Catch.Log(ex); }
                }
                return dir;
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

        public const string MCPServerName = "AI Assistant";
        public const string MCPVersion = "2.0.0";
        public const string ProtocolVersion = "2025-03-26";
    }
}
