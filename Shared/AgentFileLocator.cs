using System;
using System.Collections.Generic;
using System.IO;

namespace AI.Assistant
{
    /// <summary>
    /// Locates a plugin data file (altium_context.md, system_prompt.md, ...) that is
    /// copied next to the plugin during deploy. Search order: ProgramData\AI Assistant,
    /// plugin assembly folder, base directory. Returns null when not found.
    /// </summary>
    internal static class AgentFileLocator
    {
        public static string Find(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return null;

            var candidates = new List<string>
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AI Assistant", fileName)
            };
            try
            {
                string asmDir = Path.GetDirectoryName(typeof(AgentFileLocator).Assembly.Location);
                if (!string.IsNullOrEmpty(asmDir))
                    candidates.Add(Path.Combine(asmDir, fileName));
            }
            catch { }
            candidates.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, fileName));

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
