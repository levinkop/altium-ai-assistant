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

        public static string DocsDir
        {
            get
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                string dir = Path.Combine(appData, "AI Assistant", "docs");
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
                string baseDir = Path.GetDirectoryName(typeof(MCPSettings).Assembly.Location);
                string dir = Path.Combine(baseDir, "Skills");
                if (!Directory.Exists(dir))
                {
                    try { Directory.CreateDirectory(dir); } catch { }
                }
                return dir;
            }
        }

        /// <summary>Directory for cached web/PDF downloads (datasheets).</summary>
        public static string CacheDir
        {
            get
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                string dir = Path.Combine(appData, "AI Assistant", "cache");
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
