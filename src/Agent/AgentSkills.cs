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
        private static readonly object CacheLock = new object();
        private static string cachedFingerprint;
        private static List<SkillInfo> cachedSkills;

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

        /// <summary>Loads one or comma-separated skill ids and all required workflows in one call.</summary>
        public static string SkillRead(string name)
        {
            return ReadSkillBundle(Scan(), name);
        }

        private static string ReadSkillBundle(List<SkillInfo> skills, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Error: name is required.";
            var catalog = skills.ToDictionary(s => s.Id, StringComparer.OrdinalIgnoreCase);
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var loaded = new List<SkillInfo>();
            foreach (string id in name.Split(',', ';'))
            {
                string error = CollectSkill(catalog, id.Trim(), visited, loaded);
                if (error != null) return error;
            }
            var result = new StringBuilder("Loaded skills: " + string.Join(", ", loaded.Select(s => s.Id)) +
                ". Required workflows are included below; do not read them again.\n\n");
            foreach (var skill in loaded)
                result.Append("=== Skill: ").Append(skill.Id).Append(" ===\n").Append(skill.Body).Append("\n\n");
            if (result.Length > 60000)
                return "Error: skill bundle exceeds 60000 characters. Read one requested workflow at a time; no partial workflow was returned.";
            return result.ToString();
        }

        private static string CollectSkill(Dictionary<string, SkillInfo> catalog, string id,
            HashSet<string> visited, List<SkillInfo> loaded)
        {
            if (!catalog.TryGetValue(id, out SkillInfo skill))
                return "Error: skill '" + id + "' not found. Call skill_list to see available ids.";
            if (!visited.Add(id)) return null;
            loaded.Add(skill);
            foreach (string dependency in skill.Requires)
            {
                string error = CollectSkill(catalog, dependency, visited, loaded);
                if (error != null) return error;
            }
            return null;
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
            string dir = MCPSettings.SkillsDir;
            try
            {
                string fingerprint = Path.GetFullPath(dir) + "|" + string.Join("|",
                    Directory.GetFiles(dir, "*.md", SearchOption.AllDirectories)
                        .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                        .Select(f => { var info = new FileInfo(f); return f + ":" + info.Length + ":" + info.LastWriteTimeUtc.Ticks; }));
                lock (CacheLock)
                {
                    if (cachedSkills == null || fingerprint != cachedFingerprint)
                    {
                        cachedSkills = ScanDirectory(dir);
                        cachedFingerprint = fingerprint;
                    }
                    return new List<SkillInfo>(cachedSkills);
                }
            }
            catch (Exception ex) { Catch.Log(ex); return ScanDirectory(dir); }
        }

        internal static HashSet<string> ToolsForSkills(string names)
        {
            var skills = Scan();
            var catalog = skills.ToDictionary(s => s.Id, StringComparer.OrdinalIgnoreCase);
            var loaded = new List<SkillInfo>();
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string id in (names ?? "").Split(',', ';'))
                if (CollectSkill(catalog, id.Trim(), visited, loaded) != null) return new HashSet<string>();
            return new HashSet<string>(loaded.SelectMany(s => s.Tools), StringComparer.Ordinal);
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
                        else if (t.StartsWith("tools:", StringComparison.OrdinalIgnoreCase))
                            foreach (string tool in t.Substring(6).Split(',', ';'))
                                if (!string.IsNullOrWhiteSpace(tool)) info.Tools.Add(tool.Trim());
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
                if (!string.IsNullOrEmpty(s.Description)) sb.Append(": ").Append(s.Description);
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
            public List<string> Tools = new List<string>();
        }
    }
}
