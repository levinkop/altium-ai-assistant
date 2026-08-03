using System;
using System.IO;

namespace AI.Assistant
{
    /// <summary>
    /// Agent long-term memory. Project scope stores AI.Memory.md next to the project
    /// file (design decisions, preferences, conventions for this design); global scope
    /// stores a shared memory in %ProgramData%\AI Assistant. The agent should read the
    /// project memory before non-trivial design work and append new decisions.
    /// </summary>
    public static class AgentMemory
    {
        private static string MemoryPath(string scope)
        {
            if (string.Equals(scope, "global", StringComparison.OrdinalIgnoreCase))
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AI Assistant");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return Path.Combine(dir, "memory.md");
            }

            try
            {
                string prj = AltiumHelper.GetCurrentProjectName();
                if (!string.IsNullOrEmpty(prj) && prj != "(no project)" && File.Exists(prj))
                    return Path.Combine(Path.GetDirectoryName(prj), "AI.Memory.md");
            }
            catch { }
            return MemoryPath("global");
        }

        /// <summary>Reads agent memory. scope: project (default) or global.</summary>
        public static string MemoryRead(string scope = "project")
        {
            string path = MemoryPath(scope);
            try
            {
                if (!File.Exists(path))
                    return "(no " + scope + " memory yet at " + path + ")";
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
            string path = MemoryPath(scope);
            try
            {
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
            string path = MemoryPath(scope);
            try
            {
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
