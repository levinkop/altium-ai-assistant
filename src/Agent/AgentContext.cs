using System;
using System.IO;

namespace AI.Assistant
{
    /// <summary>
    /// Locates and loads the Altium Designer domain context file (altium_context.md)
    /// that is injected into the agent system prompt and exposed as an MCP resource.
    /// See <see cref="AgentFileLocator"/> for the search order.
    /// </summary>
    public static class AgentContext
    {
        public const string ResourceUri = "altium://context";
        public const string FileName = "AltiumContext.md";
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
            // Preserve explicit overrides from older installations, then use the packaged name.
            return AgentFileLocator.Find("altium_context.md") ?? AgentFileLocator.Find(FileName);
        }
    }
}
