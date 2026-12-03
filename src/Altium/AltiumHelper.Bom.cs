using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DXP;
using SCH;
using Newtonsoft.Json.Linq;

namespace AI.Assistant
{
    /// <summary>
    /// BOM tools: extract the bill of materials from the project schematics,
    /// export CSV/JSON, validate completeness (footprints, values, duplicates).
    /// </summary>
    public static partial class AltiumHelper
    {
        private sealed class BomRow
        {
            public string Designator;
            public string Comment;
            public string Footprint;
            public string Description;
            public string LibRef;
            public string Sheet;
            public string UniqueId;
            public Dictionary<string, string> Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        private static List<BomRow> CollectBom(string mask)
        {
            var rows = new List<BomRow>();
            IDXPProject prj = GetCurrentProject();
            if (prj == null) return rows;

            var sheets = new List<string>();
            int n = prj.DM_LogicalDocumentCount();
            for (int i = 0; i < n; i++)
            {
                IDXPDocument d = prj.Internal_DM_LogicalDocuments(i) as IDXPDocument;
                if (d == null) continue;
                if (string.Equals(d.DM_DocumentKind(), "SCH", StringComparison.OrdinalIgnoreCase))
                    sheets.Add(d.DM_FullPath());
            }

            foreach (string sheetPath in sheets)
            {
                ISch_Document doc = GetSchDocument(sheetPath, out string err);
                if (doc == null) { LogCatch("CollectBom." + sheetPath, new Exception(err)); continue; }

                ForEachSchObject(doc, SCH.TObjectId.eSchComponent, "CollectBom", obj =>
                {
                    var comp = obj as ISch_Component;
                    if (comp == null) return true;
                    string des = SchDesignatorOf(comp);
                    string comment = SchCommentOf(comp);
                    if (!string.IsNullOrEmpty(mask)
                        && des.IndexOf(mask, StringComparison.OrdinalIgnoreCase) < 0
                        && (comment ?? "").IndexOf(mask, StringComparison.OrdinalIgnoreCase) < 0)
                        return true;

                    var row = new BomRow
                    {
                        Designator = des,
                        Comment = comment,
                        Footprint = FirstFootprintName(comp),
                        Description = SafeStr(() => comp.GetState_ComponentDescription()),
                        LibRef = SafeStr(() => comp.GetState_LibReference()),
                        Sheet = Path.GetFileName(sheetPath),
                        UniqueId = SafeStr(() => comp.GetState_UniqueId())
                    };
                    ForEachSchObject(comp, SCH.TObjectId.eParameter, "CollectBom.Params", pobj =>
                    {
                        var par = pobj as ISch_Parameter;
                        if (par == null) return true;
                        string pname = SafeStr(() => par.GetState_Name());
                        if (!string.IsNullOrEmpty(pname) && !row.Parameters.ContainsKey(pname))
                            row.Parameters[pname] = SchText(par);
                        return true;
                    });
                    rows.Add(row);
                    return true;
                });
            }
            return rows;
        }

        /// <summary>
        /// Extracts the BOM from all project schematics. grouped=true merges rows by
        /// comment+footprint (with quantity and designator list). mask filters rows.
        /// </summary>
        public static string BomExtract(bool grouped = true, string mask = null)
        {
            List<BomRow> rows = CollectBom(mask);
            if (rows.Count == 0) return "Error: no schematic components found (is a project with schematic sheets open?).";

            if (!grouped)
            {
                var list = rows.Select(r => new Dictionary<string, object>
                {
                    ["Designator"] = r.Designator,
                    ["Comment"] = r.Comment,
                    ["Footprint"] = r.Footprint,
                    ["Description"] = r.Description,
                    ["LibReference"] = r.LibRef,
                    ["Sheet"] = r.Sheet,
                    ["Parameters"] = r.Parameters
                }).ToList();
                return DesignJson.ToJson(new Dictionary<string, object> { ["rows"] = list, ["count"] = list.Count });
            }

            var groups = rows.GroupBy(r => (r.Comment ?? "") + "|" + (r.Footprint ?? ""))
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => new Dictionary<string, object>
                {
                    ["Comment"] = g.First().Comment,
                    ["Footprint"] = g.First().Footprint,
                    ["Description"] = g.First().Description,
                    ["Quantity"] = g.Count(),
                    ["Designators"] = string.Join(", ", g.Select(x => x.Designator).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                }).ToList();
            return DesignJson.ToJson(new Dictionary<string, object>
            {
                ["groups"] = groups,
                ["group_count"] = groups.Count,
                ["total_components"] = rows.Count
            });
        }

        /// <summary>
        /// Exports the BOM to a file. format: csv|json. path: target file path.
        /// CSV includes union of parameter names as extra columns.
        /// </summary>
        public static string BomExport(string format, string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "Error: path is required.";
            List<BomRow> rows = CollectBom(null);
            if (rows.Count == 0) return "Error: no schematic components found.";

            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                if (string.Equals(format, "json", StringComparison.OrdinalIgnoreCase))
                {
                    var list = rows.Select(r => new Dictionary<string, object>
                    {
                        ["Designator"] = r.Designator,
                        ["Comment"] = r.Comment,
                        ["Footprint"] = r.Footprint,
                        ["Description"] = r.Description,
                        ["LibReference"] = r.LibRef,
                        ["Sheet"] = r.Sheet,
                        ["Parameters"] = r.Parameters
                    }).ToList();
                    File.WriteAllText(path, DesignJson.ToJson(list));
                }
                else
                {
                    var paramNames = rows.SelectMany(r => r.Parameters.Keys).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
                    var sb = new StringBuilder();
                    sb.Append("Designator;Comment;Footprint;Description;LibReference;Sheet");
                    foreach (string p in paramNames) sb.Append(';').Append(p);
                    sb.AppendLine();
                    foreach (var r in rows.OrderBy(x => x.Designator, StringComparer.OrdinalIgnoreCase))
                    {
                        sb.Append(Csv(r.Designator)).Append(';')
                          .Append(Csv(r.Comment)).Append(';')
                          .Append(Csv(r.Footprint)).Append(';')
                          .Append(Csv(r.Description)).Append(';')
                          .Append(Csv(r.LibRef)).Append(';')
                          .Append(Csv(r.Sheet));
                        foreach (string p in paramNames)
                            sb.Append(';').Append(Csv(r.Parameters.TryGetValue(p, out string v) ? v : ""));
                        sb.AppendLine();
                    }
                    File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
                }
                return "Exported BOM (" + rows.Count + " rows) to " + path;
            }
            catch (Exception ex)
            {
                return "Error: export failed: " + ex.Message;
            }
        }

        private static string Csv(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Contains(";") || s.Contains("\"") || s.Contains("\n")
                ? "\"" + s.Replace("\"", "\"\"") + "\""
                : s;
        }

        /// <summary>
        /// Validates the BOM: components without footprint, without comment/value,
        /// duplicate designators across sheets. Returns issue list and totals.
        /// </summary>
        public static string BomValidate()
        {
            List<BomRow> rows = CollectBom(null);
            if (rows.Count == 0) return "Error: no schematic components found.";

            var issues = new List<string>();
            int noFp = 0, noComment = 0;
            var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in rows)
            {
                if (string.IsNullOrWhiteSpace(r.Footprint)) { noFp++; issues.Add(r.Designator + ": no footprint (" + r.Sheet + ")"); }
                if (string.IsNullOrWhiteSpace(r.Comment)) { noComment++; issues.Add(r.Designator + ": no comment/value (" + r.Sheet + ")"); }
                if (seen.TryGetValue(r.Designator, out string firstSheet))
                    issues.Add(r.Designator + ": duplicate designator (" + firstSheet + " and " + r.Sheet + ")");
                else seen[r.Designator] = r.Sheet;
            }

            var root = new Dictionary<string, object>
            {
                ["total_components"] = rows.Count,
                ["missing_footprint"] = noFp,
                ["missing_comment"] = noComment,
                ["issue_count"] = issues.Count,
                ["issues"] = issues.Take(100).ToList()
            };
            return DesignJson.ToJson(root);
        }

        /// <summary>
        /// Compares two BOM JSON exports (produced by bom_export format=json) group by
        /// group: entries added/removed between the files and groups whose quantity or
        /// designator list changed. Useful for reviewing a design revision.
        /// </summary>
        public static string BomCompare(string pathA, string pathB)
        {
            if (string.IsNullOrWhiteSpace(pathA) || string.IsNullOrWhiteSpace(pathB))
                return "Error: pathA and pathB are required.";
            var a = LoadBomFile(pathA, out string errA);
            if (a == null) return "Error: " + errA;
            var b = LoadBomFile(pathB, out string errB);
            if (b == null) return "Error: " + errB;

            var groupsA = GroupBom(a);
            var groupsB = GroupBom(b);

            var keys = new HashSet<string>(groupsA.Keys, StringComparer.OrdinalIgnoreCase);
            foreach (string k in groupsB.Keys) keys.Add(k);

            var added = new List<string>();
            var removed = new List<string>();
            var changed = new List<Dictionary<string, object>>();
            foreach (string key in keys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                bool inA = groupsA.TryGetValue(key, out BomGroup ga);
                bool inB = groupsB.TryGetValue(key, out BomGroup gb);
                if (inA && !inB) { removed.Add(key); continue; }
                if (!inA && inB) { added.Add(key); continue; }
                if (ga.Quantity != gb.Quantity || !string.Equals(ga.Designators, gb.Designators, StringComparison.OrdinalIgnoreCase))
                {
                    changed.Add(new Dictionary<string, object>
                    {
                        ["Group"] = key,
                        ["QuantityA"] = ga.Quantity,
                        ["QuantityB"] = gb.Quantity,
                        ["DesignatorsA"] = ga.Designators,
                        ["DesignatorsB"] = gb.Designators
                    });
                }
            }

            return DesignJson.ToJson(new Dictionary<string, object>
            {
                ["groups_total"] = keys.Count,
                ["added_in_b"] = added,
                ["removed_in_b"] = removed,
                ["changed"] = changed,
                ["difference_count"] = added.Count + removed.Count + changed.Count
            });
        }

        /// <summary>
        /// Applies BOM data to schematic components in one batch. dataJson = JSON array of
        /// {"designator": "R1", "value": "10k", "footprint": "0603", "parameters": {"MPN": "..."}}.
        /// value sets the comment, footprint sets the Footprint parameter, parameters sets
        /// arbitrary parameters. Returns per-row errors for designators not found.
        /// </summary>
        public static string BomImport(string dataJson, string sheet = null)
        {
            if (string.IsNullOrWhiteSpace(dataJson)) return "Error: dataJson is required.";
            JArray rows;
            try { rows = JArray.Parse(dataJson); }
            catch (Exception ex) { return "Error: dataJson must be a JSON array: " + ex.Message; }
            if (rows.Count == 0) return "Error: dataJson is empty.";

            var errors = new StringBuilder();
            int ok = 0, failed = 0;
            foreach (JToken rowTok in rows)
            {
                var row = rowTok as JObject;
                if (row == null) { failed++; continue; }
                string des = row["designator"]?.ToString() ?? "";
                if (string.IsNullOrWhiteSpace(des)) { failed++; errors.AppendLine("  row without designator skipped"); continue; }

                var rowErrors = new List<string>();
                string value = row["value"]?.ToString();
                string footprint = row["footprint"]?.ToString();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    string r = SchSetComment(des, value, sheet);
                    if (ToolResult.From(r).IsError) rowErrors.Add(r);
                }
                if (!string.IsNullOrWhiteSpace(footprint))
                {
                    string r = SchSetParameter(des, "Footprint", footprint, sheet);
                    if (ToolResult.From(r).IsError) rowErrors.Add(r);
                }
                if (row["parameters"] is JObject pars)
                {
                    foreach (var prop in pars.Properties())
                    {
                        string r = SchSetParameter(des, prop.Name, prop.Value?.ToString() ?? "", sheet);
                        if (ToolResult.From(r).IsError) rowErrors.Add(r);
                    }
                }
                if (rowErrors.Count == 0) ok++;
                else
                {
                    failed++;
                    foreach (string e in rowErrors) errors.AppendLine("  " + e);
                }
            }

            string tail = failed > 0 ? "\n" + errors.ToString().TrimEnd('\n') : "";
            return "BOM import: " + ok + " component(s) updated, " + failed + " failed." + tail;
        }

        private sealed class BomGroup
        {
            public int Quantity;
            public readonly List<string> DesignatorsList = new List<string>();
            public string Designators;
        }

        private static Dictionary<string, BomGroup> GroupBom(List<Dictionary<string, object>> rows)
        {
            var groups = new Dictionary<string, BomGroup>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in rows)
            {
                string comment = r.TryGetValue("Comment", out object c) && c != null ? c.ToString() : "";
                string fp = r.TryGetValue("Footprint", out object f) && f != null ? f.ToString() : "";
                string des = r.TryGetValue("Designator", out object d) && d != null ? d.ToString() : "";
                string key = comment + "|" + fp;
                if (!groups.TryGetValue(key, out BomGroup g))
                {
                    g = new BomGroup();
                    groups[key] = g;
                }
                g.Quantity++;
                if (!string.IsNullOrEmpty(des))
                    g.DesignatorsList.Add(des);
            }
            // Stable, order-independent designator string so two BOM files with the same
            // parts but different row order compare equal (bom_compare).
            foreach (var g in groups.Values)
                g.Designators = string.Join(", ", g.DesignatorsList.OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
            return groups;
        }

        private static List<Dictionary<string, object>> LoadBomFile(string path, out string error)
        {
            error = null;
            if (!File.Exists(path)) { error = "file not found: " + path; return null; }
            try
            {
                var rows = Newtonsoft.Json.JsonConvert.DeserializeObject<List<Dictionary<string, object>>>(File.ReadAllText(path));
                if (rows == null) { error = "not a BOM JSON array (expected bom_export format=json output)."; return null; }
                return rows;
            }
            catch (Exception ex) { error = "BOM JSON parse failed: " + ex.Message; return null; }
        }
    }
}
