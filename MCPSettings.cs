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
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                string dir = Path.Combine(appData, "AI Assistant");
                if (!Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                return Path.Combine(dir, "ai_assistant.log");
            }
        }

        public const string MCPServerName = "AI Assistant";
        public const string MCPVersion = "1.0.0";
        public const string ProtocolVersion = "2025-03-26";
    }
}
