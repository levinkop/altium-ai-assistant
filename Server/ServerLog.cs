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
        private static readonly System.Text.UTF8Encoding Utf8 = new System.Text.UTF8Encoding(true); // with BOM so editors/IDEs decode it as UTF-8

        /// <summary>
        /// Raised for every <see cref="Write(string,string)"/> call so the MCP server can
        /// forward log lines to connected clients as logging/notifications (MCP logging
        /// capability). Subscribers must be re-entrant and never call back into
        /// <c>ServerLog</c> synchronously (the event is raised inside a lock).
        /// </summary>
        public static event Action<string, string> Message;

        /// <summary>Appends a message to the plugin log file. Never throws.</summary>
        public static void Write(string message)
        {
            Write(null, message);
        }

        /// <summary>Logs a message with an optional subsystem prefix, e.g. "MCP", "LLM", "SDK".</summary>
        public static void Write(string source, string message)
        {
            string line = string.IsNullOrEmpty(source) ? message : source + ": " + message;
            lock (Sync)
            {
                try
                {
                    File.AppendAllText(MCPSettings.LogPath,
                        $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {line}" + Environment.NewLine, Utf8);
                }
                catch (Exception ex) { Catch.Log(ex); }
                Action<string, string> evt = Message;
                if (evt != null)
                {
                    try { evt(source ?? "", message ?? ""); }
                    catch (Exception ex) { try { File.AppendAllText(MCPSettings.LogPath, "[broadcast failed] " + ex.Message + Environment.NewLine, Utf8); } catch { } }
                }
            }
        }
    }

    /// <summary>
    /// Swallow-and-log helper for catch blocks. Logs the exception message with the
    /// catching method name so no failure is silently dropped, without changing
    /// control flow. Meant for best-effort cleanup / optional-read catches.
    /// </summary>
    public static class Catch
    {
        /// <summary>Logs an exception with its catching method name. Never throws.</summary>
        public static void Log(Exception ex)
        {
            try
            {
                string context = "";
                try
                {
                    var frame = new System.Diagnostics.StackTrace().GetFrame(1);
                    if (frame != null && frame.GetMethod() != null)
                        context = frame.GetMethod().Name;
                }
                catch (Exception innerEx) { ServerLog.Write("CAUGHT", "context lookup failed: " + innerEx.Message); }
                ServerLog.Write("CAUGHT", (context.Length == 0 ? "" : context + ": ") + (ex == null ? "null" : ex.Message));
            }
            catch (Exception writeEx) { ServerLog.Write("CAUGHT", "logging failed: " + writeEx.Message); }
        }

        /// <summary>Logs a context tag plus the exception. Never throws.</summary>
        public static void Log(string context, Exception ex)
        {
            try
            {
                ServerLog.Write("CAUGHT", context + ": " + (ex == null ? "null" : ex.Message));
            }
            catch (Exception writeEx) { ServerLog.Write("CAUGHT", "logging failed: " + writeEx.Message); }
        }
    }
}
