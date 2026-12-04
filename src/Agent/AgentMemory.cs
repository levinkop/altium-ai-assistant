using System;
using System.IO;

namespace AI.Assistant
{
    /// <summary>
    /// Agent long-term memory, stored under the plugin data directory and keyed by
    /// the full project path to prevent unrelated projects from sharing decisions.
    /// </summary>
    public static class AgentMemory
    {
        private static string MemoryPath(string scope)
        {
            if (string.Equals(scope, "global", StringComparison.OrdinalIgnoreCase))
            {
                string dir = MCPSettings.DataDir;
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return Path.Combine(dir, "memory.md");
            }

            try
            {
                string prj = AltiumHelper.GetCurrentProjectName();
                if (!string.IsNullOrEmpty(prj) && prj != "(no project)" && File.Exists(prj))
                {
                    string directory = Path.Combine(MCPSettings.DataDir, "project-memory");
                    Directory.CreateDirectory(directory);
                    using (var hash = System.Security.Cryptography.SHA256.Create())
                    {
                        byte[] bytes = hash.ComputeHash(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(prj).ToUpperInvariant()));
                        return Path.Combine(directory, BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant() + ".md");
                    }
                }
            }
            catch (Exception ex) { Catch.Log(ex); }
            throw new InvalidOperationException("No saved project is selected for project memory. Use global scope explicitly if intended.");
        }

        /// <summary>Reads agent memory. scope: project (default) or global.</summary>
        public static string MemoryRead(string scope = "project")
        {
            try
            {
                string path = MemoryPath(scope);
                if (!File.Exists(path))
                {
                    if (!string.Equals(scope, "global", StringComparison.OrdinalIgnoreCase))
                    {
                        string project = AltiumHelper.GetCurrentProjectName();
                        string legacy = Path.Combine(Path.GetDirectoryName(project), "AI.Memory.md");
                        if (File.Exists(legacy))
                            return "Legacy project memory from " + legacy + ":\n" + File.ReadAllText(legacy);
                    }
                    return "(no " + scope + " memory yet at " + path + ")";
                }
                string text = File.ReadAllText(path);
                return text.Length == 0 ? "(empty memory)" : text;
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        /// <summary>Replaces agent memory content. scope: project or global.</summary>
        public static string MemoryWrite(string scope, string content)
        {
            try
            {
                string path = MemoryPath(scope);
                File.WriteAllText(path, content ?? "");
                return "Memory written: " + path;
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        /// <summary>Appends a note to agent memory. scope: project or global.</summary>
        public static string MemoryAppend(string scope, string text)
        {
            try
            {
                string path = MemoryPath(scope);
                File.AppendAllText(path, (File.Exists(path) && new FileInfo(path).Length > 0 ? "\n" : "") + (text ?? "") + "\n");
                return "Memory updated: " + path;
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }
    }
}
