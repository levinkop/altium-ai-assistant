using System;
using System.Collections.Generic;
using System.IO;

namespace AI.Assistant
{
    /// <summary>
    /// Locates and loads the Altium Designer domain context file (altium_context.md)
    /// that is injected into the agent system prompt and exposed as an MCP resource.
    /// Search order: ProgramData\AI Assistant, plugin assembly folder, base directory.
    /// </summary>
    public static class AgentContext
    {
        public const string ResourceUri = "altium://context";
        public const string FileName = "altium_context.md";
        public const string ResourceName = "Altium Designer Context";
        public const string ResourceMime = "text/markdown";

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
                string asmDir = Path.GetDirectoryName(typeof(AgentContext).Assembly.Location);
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
