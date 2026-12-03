extern alias SDKInterfaces;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using PCB;

namespace AI.Assistant
{
    /// <summary>
    /// Engineering-check tools: silkscreen-vs-pad conflicts, design-rule coverage,
    /// net length vs target, and a markdown design-report export. Read-only except the
    /// report file (written to the user's data dir).
    /// </summary>
    public static partial class AltiumHelper
    {
        // ------------------------------------------------------------------ silkscreen check

        private sealed class PrimRect
        {
            public string Name;
            public string Layer;
            public string Net;
            public double X1, Y1, X2, Y2;
        }

        /// <summary>
        /// Detects silkscreen (overlay text/track/arc/fill/region) that overlaps pads on
        /// the same board side within gap_mm (default 0.1 mm). Overlay text on a pad is a
        /// classic fab/assembly problem (solder wets the text or the text is covered).
        /// Returns silk/pad counts and per-conflict details.
        /// </summary>
        public static string PcbCheckSilkscreen(double gap_mm = 0.1)
        {
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            double gap = Math.Max(0, gap_mm);
            var silk = new List<PrimRect>();
            var pads = new List<PrimRect>();

            CollectSilk(board, PCB.TObjectId.eTextObject, silk);
            CollectSilk(board, PCB.TObjectId.eTrackObject, silk);
            CollectSilk(board, PCB.TObjectId.eArcObject, silk);
            CollectSilk(board, PCB.TObjectId.eFillObject, silk);
            CollectSilk(board, PCB.TObjectId.eRegionObject, silk);

            ForEachPcbObject(board, PCB.TObjectId.ePadObject, "PcbCheckSilkscreen.Pads", prim =>
            {
                string layer = LayerNameOf(prim);
                if (layer != "TopLayer" && layer != "BottomLayer" && layer != "MultiLayer") return true;
                var bb = BBoxMm(prim);
                if (bb.Count == 0) return true;
                pads.Add(new PrimRect
                {
                    Name = "",
                    Layer = layer,
                    Net = NetNameOf(prim),
                    X1 = (double)bb["x1"], Y1 = (double)bb["y1"], X2 = (double)bb["x2"], Y2 = (double)bb["y2"]
                });
                return true;
            });

            var overlaps = new List<Dictionary<string, object>>();
            foreach (var s in silk)
            {
                foreach (var p in pads)
                {
                    if (!SilkMatchesPad(s.Layer, p.Layer)) continue;
                    if (s.X1 - gap < p.X2 && s.X2 + gap > p.X1 && s.Y1 - gap < p.Y2 && s.Y2 + gap > p.Y1)
                    {
                        double ovx = Math.Min(s.X2, p.X2) - Math.Max(s.X1, p.X1);
                        double ovy = Math.Min(s.Y2, p.Y2) - Math.Max(s.Y1, p.Y1);
                        overlaps.Add(new Dictionary<string, object>
                        {
                            ["Silkscreen"] = s.Name,
                            ["Layer"] = s.Layer,
                            ["PadNet"] = p.Net,
                            ["OverlapX_mm"] = Math.Round(Math.Max(0, ovx), 3),
                            ["OverlapY_mm"] = Math.Round(Math.Max(0, ovy), 3)
                        });
                    }
                }
            }

            return DesignJson.ToJson(new Dictionary<string, object>
            {
                ["silk_objects"] = silk.Count,
                ["pads_checked"] = pads.Count,
                ["overlap_count"] = overlaps.Count,
                ["overlaps"] = overlaps
            });
        }

        private static void CollectSilk(IPCB_Board board, PCB.TObjectId objectId, List<PrimRect> silk)
        {
            ForEachPcbObject(board, objectId, "PcbCheckSilkscreen." + objectId, prim =>
            {
                string layer = LayerNameOf(prim);
                if (layer.IndexOf("Overlay", StringComparison.OrdinalIgnoreCase) < 0) return true;
                var bb = BBoxMm(prim);
                if (bb.Count == 0) return true;
                silk.Add(new PrimRect
                {
                    Name = SilkName(prim),
                    Layer = layer,
                    X1 = (double)bb["x1"], Y1 = (double)bb["y1"], X2 = (double)bb["x2"], Y2 = (double)bb["y2"]
                });
                return true;
            });
        }

        private static string SilkName(IPCB_Primitive prim)
        {
            try
            {
                if (prim is IPCB_Text text)
                {
                    string s = SafeStr(() => text.GetState_Text());
                    return string.IsNullOrWhiteSpace(s) ? "text" : s;
                }
            }
            catch (Exception ex) { Catch.Log(ex); }
            return prim.GetType().Name;
        }

        private static bool SilkMatchesPad(string silkLayer, string padLayer)
        {
            bool top = silkLayer.IndexOf("TopOverlay", StringComparison.OrdinalIgnoreCase) >= 0;
            bool bottom = silkLayer.IndexOf("BottomOverlay", StringComparison.OrdinalIgnoreCase) >= 0;
            if (top && (padLayer == "TopLayer" || padLayer == "MultiLayer")) return true;
            if (bottom && (padLayer == "BottomLayer" || padLayer == "MultiLayer")) return true;
            return false;
        }

        // ------------------------------------------------------------------ rule coverage

        /// <summary>
        /// Design-rule coverage report: every design rule with its scopes, every net
        /// class and whether a rule references it, plus nets that belong to no class.
        /// Use after rules-setup to confirm each class has explicit clearance/width rules.
        /// </summary>
        public static string PcbRuleCoverage()
        {
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            var rules = new List<Dictionary<string, object>>();
            ForEachPcbObject(board, PCB.TObjectId.eRuleObject, "PcbRuleCoverage.Rules", prim =>
            {
                var rule = prim as IPCB_Rule;
                if (rule == null) return true;
                rules.Add(new Dictionary<string, object>
                {
                    ["Name"] = SafeStr(() => rule.GetState_Name()),
                    ["Kind"] = RuleKindName(rule),
                    ["Scope1"] = SafeStr(() => rule.GetState_Scope1Expression()),
                    ["Scope2"] = SafeStr(() => rule.GetState_Scope2Expression())
                });
                return true;
            });

            var classes = new List<Dictionary<string, object>>();
            var allMembers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ForEachPcbObject(board, PCB.TObjectId.eClassObject, "PcbRuleCoverage.Classes", prim =>
            {
                var cls = prim as IPCB_ObjectClass;
                if (cls == null) return true;
                // Only members of net classes count for net-rule coverage; component and
                // layer class members are not nets and must not inflate allMembers.
                int memberKind = 0;
                try { memberKind = cls.Internal_GetState_MemberKind(); } catch (Exception ex) { Catch.Log(ex); }
                bool isNetClass = memberKind == (int)PCB.TClassMemberKind.eClassMemberKind_Net;
                var members = new List<string>();
                for (int i = 0; i < 10000; i++)
                {
                    string m;
                    try { m = cls.GetState_MemberName(i); } catch { break; }
                    if (string.IsNullOrEmpty(m)) break;
                    members.Add(m);
                    if (isNetClass) allMembers.Add(m);
                    if (members.Count >= 500) break;
                }
                string name = SafeStr(() => cls.GetState_Name());
                var matching = rules.Where(r =>
                {
                    string s1 = (r["Scope1"] ?? "").ToString();
                    string s2 = (r["Scope2"] ?? "").ToString();
                    return s1.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0
                        || s2.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0;
                }).Select(r => r["Name"].ToString()).ToList();
                classes.Add(new Dictionary<string, object>
                {
                    ["Name"] = name,
                    ["MemberKind"] = SafeInt(() => cls.Internal_GetState_MemberKind()),
                    ["MemberCount"] = members.Count,
                    ["Covered"] = matching.Count > 0,
                    ["MatchingRules"] = matching
                });
                return true;
            });

            var uncategorized = new List<string>();
            int totalNets = 0;
            ForEachPcbObject(board, PCB.TObjectId.eNetObject, "PcbRuleCoverage.Nets", prim =>
            {
                var net = prim as IPCB_Net;
                if (net == null) return true;
                totalNets++;
                string n = SafeStr(() => net.GetState_Name());
                if (string.IsNullOrEmpty(n)) return true;
                if (!allMembers.Contains(n)) uncategorized.Add(n);
                return true;
            });
            if (uncategorized.Count > 50) uncategorized = uncategorized.Take(50).ToList();

            bool hasDefault = rules.Any(r =>
                (r["Scope1"]?.ToString().IndexOf("All", StringComparison.OrdinalIgnoreCase) ?? -1) >= 0);

            return DesignJson.ToJson(new Dictionary<string, object>
            {
                ["rule_count"] = rules.Count,
                ["rules"] = rules,
                ["net_class_count"] = classes.Count,
                ["net_classes"] = classes,
                ["total_nets"] = totalNets,
                ["uncategorized_net_count"] = totalNets - allMembers.Count,
                ["uncategorized_nets"] = uncategorized,
                ["has_default_all_rule"] = hasDefault
            });
        }

        private static string RuleKindName(IPCB_Rule rule)
        {
            try
            {
                if (rule is IPCB_ClearanceConstraint) return "Clearance";
            }
            catch (Exception ex) { Catch.Log(ex); }
            try
            {
                string[] names = { "MaxMinWidth", "MinimumAnnularRing", "SolderMask", "PasteMask", "Width", "Annular" };
                foreach (Type iface in rule.GetType().GetInterfaces())
                {
                    string n = iface.Name;
                    foreach (string marker in names)
                        if (n.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0)
                            return n;
                }
            }
            catch (Exception ex) { Catch.Log(ex); }
            return "Rule";
        }

        // ------------------------------------------------------------------ net length target

        /// <summary>
        /// Reports a net's routed length against a target (for length matching on
        /// high-speed nets). within_tolerance = |current - target| &lt;= tolerance_mm.
        /// </summary>
        public static string PcbNetLengthTarget(string netName, double target_mm, double tolerance_mm = 5)
        {
            if (string.IsNullOrWhiteSpace(netName)) return "Error: netName is required.";
            if (target_mm <= 0) return "Error: target_mm must be positive.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            double routed = 0;
            int segments = 0, vias = 0, unrouted = 0;
            ForEachPcbObject(board, PCB.TObjectId.eTrackObject, "PcbNetLengthTarget.Tracks", prim =>
            {
                if (!string.Equals(NetNameOf(prim), netName, StringComparison.OrdinalIgnoreCase)) return true;
                var t = prim as IPCB_Track;
                if (t == null) return true;
                double dx = CoordToMMs(t.GetState_X2()) - CoordToMMs(t.GetState_X1());
                double dy = CoordToMMs(t.GetState_Y2()) - CoordToMMs(t.GetState_Y1());
                routed += Math.Sqrt(dx * dx + dy * dy);
                segments++;
                return true;
            });
            ForEachPcbObject(board, PCB.TObjectId.eViaObject, "PcbNetLengthTarget.Vias", prim =>
            {
                if (string.Equals(NetNameOf(prim), netName, StringComparison.OrdinalIgnoreCase)) vias++;
                return true;
            });
            ForEachPcbObject(board, PCB.TObjectId.eFromToObject, "PcbNetLengthTarget.FromTo", prim =>
            {
                var ft = prim as IPCB_FromTo;
                if (ft == null) return true;
                try
                {
                    if (string.Equals(IPCB_FromToHelper.GetNet(ft)?.GetState_Name(), netName, StringComparison.OrdinalIgnoreCase))
                        unrouted++;
                }
                catch (Exception ex) { Catch.Log(ex); }
                return true;
            });

            double delta = routed - target_mm;
            return DesignJson.ToJson(new Dictionary<string, object>
            {
                ["Net"] = netName,
                ["RoutedLength_mm"] = Math.Round(routed, 3),
                ["TargetLength_mm"] = target_mm,
                ["Tolerance_mm"] = tolerance_mm,
                ["Delta_mm"] = Math.Round(delta, 3),
                ["WithinTolerance"] = Math.Abs(delta) <= tolerance_mm,
                ["NeedsMeander_mm"] = delta < -tolerance_mm ? Math.Round(-delta, 3) : 0,
                ["TrackSegments"] = segments,
                ["ViaCount"] = vias,
                ["UnroutedConnections"] = unrouted
            });
        }

        // ------------------------------------------------------------------ design report export

        /// <summary>
        /// Exports a readable markdown report of the current design state (project,
        /// schematic, PCB, DRC, BOM, rules, unrouted) to the data dir and returns the
        /// file path. Useful for reviews, handoffs and documentation.
        /// </summary>
        public static string DesignReportExport()
        {
            try
            {
                string project = "";
                try { project = GetCurrentProjectName(); } catch (Exception ex) { Catch.Log(ex); }
                string projSafe = string.IsNullOrEmpty(project) || project == "(no project)"
                    ? "design"
                    : (Path.GetFileNameWithoutExtension(project) ?? "design");
                string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                string dir = Path.Combine(MCPSettings.DataDir, "reports");
                try { Directory.CreateDirectory(dir); } catch (Exception ex) { Catch.Log(ex); }
                string path = Path.Combine(dir, projSafe + "_report_" + stamp + ".md");

                var sb = new StringBuilder();
                sb.AppendLine("# Design report: " + projSafe);
                sb.AppendLine();
                sb.AppendLine("Generated: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine();

                AppendJsonSection(sb, "Project", GetProjectSummary());
                AppendJsonSection(sb, "Schematic", SchListSheets());
                AppendJsonSection(sb, "PCB", GetBoardInfo());
                AppendJsonSection(sb, "Design health", ParseReportJson(DesignHealthReport()));
                AppendJsonSection(sb, "Unrouted", ParseReportJson(PcbUnroutedSummary()));
                AppendJsonSection(sb, "Rules", ParseReportJson(PcbRuleCoverage()));
                AppendJsonSection(sb, "Compile violations", ParseReportJson(ProjectGetViolations(30)));
                AppendJsonSection(sb, "BOM validation", ParseReportJson(BomValidate()));

                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
                int bytes = Encoding.UTF8.GetByteCount(sb.ToString());
                return "Design report written: " + path + " (" + bytes + " bytes).";
            }
            catch (Exception ex)
            {
                Catch.Log("DesignReportExport", ex);
                return "Error: " + ex.Message;
            }
        }

        private static JToken ParseReportJson(string json)
        {
            try { return JToken.Parse(json ?? ""); } catch { return new JValue(json ?? ""); }
        }

        private static void AppendJsonSection(StringBuilder sb, string title, object value)
        {
            sb.AppendLine("## " + title);
            sb.AppendLine();
            try
            {
                JToken t = value is JToken ? (JToken)value : JToken.FromObject(value);
                sb.AppendLine("```json");
                sb.AppendLine(t.ToString(Newtonsoft.Json.Formatting.Indented));
                sb.AppendLine("```");
            }
            catch (Exception ex)
            {
                sb.AppendLine("(unavailable: " + ex.Message + ")");
            }
            sb.AppendLine();
        }
    }
}
