using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AI.Assistant
{
    /// <summary>
    /// Agent skills: markdown workflow recipes stored in the Skills folder next to the
    /// plugin. A skill teaches the agent a multi-step procedure (e.g. "create a symbol
    /// from a datasheet"). File name = skill id; first "# " heading = title;
    /// a line starting with "description:" becomes the summary.
    /// Public static methods are auto-registered as MCP tools.
    /// </summary>
    public static class AgentSkills
    {
        /// <summary>Lists available skills: id, title, description.</summary>
        public static string SkillList()
        {
            var skills = Scan();
            if (skills.Count == 0)
                return "No skills found in " + MCPSettings.SkillsDir + ". Add *.md files with workflows.";
            var sb = new StringBuilder("Available skills (" + skills.Count + "):\n");
            foreach (var s in skills)
                sb.Append("- ").Append(s.Id).Append(": ").Append(s.Title)
                  .Append(string.IsNullOrEmpty(s.Description) ? "" : " — " + s.Description).Append('\n');
            sb.Append("Call skill_read(id) to load a skill's workflow.");
            return sb.ToString();
        }

        /// <summary>Loads the full workflow text of a skill by id (file name without .md).</summary>
        public static string SkillRead(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Error: name is required.";
            foreach (var s in Scan())
                if (string.Equals(s.Id, name, StringComparison.OrdinalIgnoreCase))
                    return s.Body;
            return "Error: skill '" + name + "' not found. Call skill_list to see available ids.";
        }

        internal static List<SkillInfo> Scan()
        {
            var result = new List<SkillInfo>();
            try
            {
                string dir = MCPSettings.SkillsDir;
                if (!Directory.Exists(dir)) return result;
                foreach (string file in Directory.GetFiles(dir, "*.md"))
                {
                    string body;
                    try { body = File.ReadAllText(file); } catch { continue; }
                    var info = new SkillInfo
                    {
                        Id = Path.GetFileNameWithoutExtension(file),
                        Body = body
                    };
                    foreach (string line in body.Split('\n'))
                    {
                        string t = line.Trim();
                        if (info.Title == null && t.StartsWith("# "))
                            info.Title = t.Substring(2).Trim();
                        else if (info.Description == null && t.StartsWith("description:", StringComparison.OrdinalIgnoreCase))
                            info.Description = t.Substring(12).Trim();
                        if (info.Title != null && info.Description != null) break;
                    }
                    if (info.Title == null) info.Title = info.Id;
                    result.Add(info);
                }
                result.Sort((a, b) => string.Compare(a.Id, b.Id, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception ex) { Catch.Log(ex); }
            return result;
        }

        /// <summary>One-line summary of skills for the system prompt.</summary>
        internal static string PromptSummary()
        {
            var skills = Scan();
            if (skills.Count == 0) return null;
            var sb = new StringBuilder();
            foreach (var s in skills)
                sb.Append("- ").Append(s.Id).Append(string.IsNullOrEmpty(s.Description) ? "" : ": " + s.Description).Append('\n');
            return sb.ToString();
        }

        internal sealed class SkillInfo
        {
            public string Id;
            public string Title;
            public string Description;
            public string Body;
        }
    }
}
