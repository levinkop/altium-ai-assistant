using System;
using System.Collections.Generic;
using System.IO;

namespace AI.Assistant
{
    /// <summary>
    /// Locates and loads the external system prompt file (system_prompt.md) that is
    /// injected into the agent system prompt. It is copied next to the plugin during
    /// deploy and can be edited without rebuilding. Search order: ProgramData\AI Assistant,
    /// plugin assembly folder, base directory. Returns null when not found so the caller
    /// can fall back to its built-in prompt.
    /// </summary>
    public static class AgentSystemPrompt
    {
        public const string FileName = "system_prompt.md";
        public const string ToolListToken = "{{TOOLS}}";

        public static string Load()
        {
            string path = FindPath();
            if (path == null) return null;
            try { return File.ReadAllText(path); } catch { return null; }
        }

        public static string FindPath()
        {
            var candidates = new List<string>
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AI Assistant", FileName)
            };
            try
            {
                string asmDir = Path.GetDirectoryName(typeof(AgentSystemPrompt).Assembly.Location);
                if (!string.IsNullOrEmpty(asmDir))
                    candidates.Add(Path.Combine(asmDir, FileName));
            }
            catch { }
            candidates.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, FileName));

            foreach (string path in candidates)
            {
                try
                {
                    if (File.Exists(path))
                        return path;
                }
                catch { }
            }
            return null;
        }
    }
}
