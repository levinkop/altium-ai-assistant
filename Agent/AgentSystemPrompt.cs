using System;

namespace AI.Assistant
{
    /// <summary>
    /// Locates and loads the external system prompt file (system_prompt.md) that is
    /// injected into the agent system prompt. It is copied next to the plugin during
    /// deploy and can be edited without rebuilding. See <see cref="AgentFileLocator"/>
    /// for the search order. Returns null when not found so the caller can fall back
    /// to its built-in prompt.
    /// </summary>
    public static class AgentSystemPrompt
    {
        public const string FileName = "system_prompt.md";
        public const string ToolListToken = "{{TOOLS}}";

        public static string Load()
        {
            string path = FindPath();
            if (path == null) return null;
            try { return System.IO.File.ReadAllText(path); } catch { return null; }
        }

        public static string FindPath()
        {
            return AgentFileLocator.Find(FileName);
        }
    }
}
