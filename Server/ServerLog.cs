using System;
using System.IO;

namespace AI.Assistant
{
    /// <summary>
    /// Centralized file logging for the plugin. All subsystems (MCP server,
    /// LLM client, SDK invoker) write to the same log file configured in
    /// <see cref="MCPSettings.LogPath"/>.
    /// </summary>
    public static class ServerLog
    {
        private static readonly object Sync = new object();

        /// <summary>Appends a message to the plugin log file. Never throws.</summary>
        public static void Write(string message)
        {
            lock (Sync)
            {
                try
                {
                    File.AppendAllText(MCPSettings.LogPath,
                        $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}" + Environment.NewLine);
                }
                catch { }
            }
        }

        /// <summary>Logs a message with a subsystem prefix, e.g. "MCP", "LLM", "SDK".</summary>
        public static void Write(string source, string message)
        {
            Write(source + ": " + message);
        }
    }
}
