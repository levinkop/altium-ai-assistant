using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace AI.Assistant
{
    /// <summary>
    /// Agent skills: markdown workflow recipes stored in the Skills folder next to the
    /// plugin. A skill teaches the agent a multi-step procedure (e.g. "create a symbol
    /// from a datasheet"). File name = skill id; first "# " heading = title; lines
    /// starting with "description:", "topics:" or "requires:" become metadata.
    /// Reference skills (standards, calculations, heuristics) are also served to MCP
    /// clients via the altium://reference/{topic} resource.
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
                  .Append(string.IsNullOrEmpty(s.Category) ? "" : " [" + s.Category + "]")
                  .Append(string.IsNullOrEmpty(s.Description) ? "" : " — " + s.Description)
                  .Append(s.Requires.Count == 0 ? "" : " [requires: " + string.Join(", ", s.Requires) + "]")
                  .Append('\n');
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

        /// <summary>Resolves a skill body by topic or id (used by the altium://reference resource).</summary>
        public static string SkillReference(string topic)
        {
            if (string.IsNullOrWhiteSpace(topic)) return "Error: topic is required.";
            SkillInfo skill = FindByTopic(topic);
            if (skill == null)
                return "Error: no reference skill for '" + topic + "'. Try one of: " + string.Join(", ", ListTopicAliases());
            return skill.Body;
        }

        /// <summary>Finds a skill whose id matches, contains, or whose topics line contains the given term.</summary>
        internal static SkillInfo FindByTopic(string topic)
        {
            if (string.IsNullOrWhiteSpace(topic)) return null;
            string t = topic.Trim().ToLowerInvariant();
            foreach (var s in Scan())
            {
                if (string.Equals(s.Id, t, StringComparison.OrdinalIgnoreCase)) return s;
                foreach (string alias in s.Topics)
                    if (string.Equals(alias, t, StringComparison.OrdinalIgnoreCase)) return s;
            }
            // Prefix/contains fallback over ids and aliases (e.g. "standard" -> reference-standards).
            foreach (var s in Scan())
            {
                if (s.Id.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0) return s;
                if (s.Topics.Any(a => a.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0)) return s;
            }
            return null;
        }

        /// <summary>All topic aliases of all reference-tagged skills (for error messages).</summary>
        internal static List<string> ListTopicAliases()
        {
            var list = new List<string>();
            foreach (var s in Scan())
            {
                if (s.Topics.Count > 0 || s.Id.StartsWith("reference-", StringComparison.OrdinalIgnoreCase))
                {
                    list.Add(s.Id);
                    list.AddRange(s.Topics);
                }
            }
            return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Ids of the reference-tagged skills (used to advertise altium://reference resources).</summary>
        internal static List<string> ListReferenceIds()
        {
            var list = new List<string>();
            foreach (var s in Scan())
            {
                if (s.Topics.Count > 0 || s.Id.StartsWith("reference-", StringComparison.OrdinalIgnoreCase))
                    list.Add(s.Id);
            }
            return list;
        }

        internal static List<SkillInfo> Scan()
        {
            return ScanDirectory(MCPSettings.SkillsDir);
        }

        internal static List<SkillInfo> ScanDirectory(string dir)
        {
            var result = new List<SkillInfo>();
            try
            {
                dir = Path.GetFullPath(dir);
                if (!Directory.Exists(dir)) return result;
                foreach (string file in Directory.GetFiles(dir, "*.md", SearchOption.AllDirectories)
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    string body;
                    try { body = File.ReadAllText(file); } catch { continue; }
                    var info = new SkillInfo
                    {
                        Id = Path.GetFileNameWithoutExtension(file),
                        Category = Path.GetDirectoryName(file).Substring(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Length)
                            .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Replace('\\', '/'),
                        Body = body
                    };
                    foreach (string line in body.Split('\n'))
                    {
                        string t = line.Trim();
                        if (info.Title == null && t.StartsWith("# "))
                            info.Title = t.Substring(2).Trim();
                        else if (info.Description == null && t.StartsWith("description:", StringComparison.OrdinalIgnoreCase))
                            info.Description = t.Substring(12).Trim();
                        else if (t.StartsWith("topics:", StringComparison.OrdinalIgnoreCase))
                        {
                            foreach (string p in t.Substring(7).Split(',', ';'))
                                if (!string.IsNullOrWhiteSpace(p)) info.Topics.Add(p.Trim());
                        }
                        else if (t.StartsWith("requires:", StringComparison.OrdinalIgnoreCase))
                        {
                            foreach (string q in t.Substring(9).Split(',', ';'))
                                if (!string.IsNullOrWhiteSpace(q)) info.Requires.Add(q.Trim());
                        }
                        if (info.Title != null && info.Description != null && info.Topics.Count > 0 && info.Requires.Count > 0) break;
                    }
                    if (info.Title == null) info.Title = info.Id;
                    result.Add(info);
                }
                // Prefer categorized files over flat copies left by older deployments.
                result = result.OrderByDescending(s => !string.IsNullOrEmpty(s.Category))
                    .GroupBy(s => s.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
                    .OrderBy(s => s.Category, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(s => s.Id, StringComparer.OrdinalIgnoreCase).ToList();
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
            {
                sb.Append("- ").Append(s.Id);
                if (!string.IsNullOrEmpty(s.Category)) sb.Append(" [").Append(s.Category).Append("]");
                if (!string.IsNullOrEmpty(s.Description)) sb.Append(": ").Append(s.Description);
                if (s.Requires.Count > 0) sb.Append(" [requires: ").Append(string.Join(", ", s.Requires)).Append("]");
                sb.Append('\n');
            }
            return sb.ToString();
        }

        internal sealed class SkillInfo
        {
            public string Id;
            public string Category;
            public string Title;
            public string Description;
            public string Body;
            public List<string> Topics = new List<string>();
            public List<string> Requires = new List<string>();
        }
    }
}
