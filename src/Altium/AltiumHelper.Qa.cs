extern alias SDKInterfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using PCB;

namespace AI.Assistant
{
    /// <summary>
    /// Design QA tools: aggregated health report, PCB component overlap detection,
    /// unrouted summary and schematic-to-PCB alignment checks. All are read-only.
    /// </summary>
    public static partial class AltiumHelper
    {
        /// <summary>
        /// One-call design health report: schematic/PCB component counts, BOM issues
        /// (missing footprint/comment, duplicates), unrouted connections (total + per
        /// net), last compile violations and board size. Start here when asked to
        /// review or "check" the design.
        /// </summary>
        public static string DesignHealthReport()
        {
            var report = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            try { report["Project"] = GetCurrentProjectName(); } catch (Exception ex) { Catch.Log(ex); }

            try
            {
                var sheets = SchListSheets();
                report["SchematicSheets"] = sheets.Count;
                JObject bom = ParseJson(BomValidate());
                if (bom != null)
                {
                    report["SchematicComponents"] = bom.Value<int?>("total_components") ?? 0;
                    report["BomMissingFootprint"] = bom.Value<int?>("missing_footprint") ?? 0;
                    report["BomMissingComment"] = bom.Value<int?>("missing_comment") ?? 0;
                    report["BomIssueCount"] = bom.Value<int?>("issue_count") ?? 0;
                }
            }
            catch (Exception ex) { LogCatch("DesignHealthReport.Sch", ex); }

            try
            {
                var boardInfo = GetBoardInfo();
                if (boardInfo.Count > 0 && boardInfo[0].ContainsKey("BoardName"))
                {
                    var bi = boardInfo[0];
                    report["PcbPresent"] = true;
                    report["PcbComponents"] = bi.ContainsKey("ComponentCount") ? bi["ComponentCount"] : 0;
                    if (bi.ContainsKey("BoardSize_mm")) report["BoardSize_mm"] = bi["BoardSize_mm"];
                    report["PcbLayers"] = ListLayers().Count;
                    var unrouted = PcbListUnrouted();
                    report["UnroutedConnections"] = unrouted.Count;
                    report["UnroutedByNet"] = GroupUnrouted(unrouted);
                }
                else
                {
                    report["PcbPresent"] = false;
                }
            }
            catch (Exception ex) { LogCatch("DesignHealthReport.Pcb", ex); }

            try
            {
                Match m = Regex.Match(ProjectGetViolations(10), @"Violations:\s*(\d+)");
                report["CompileViolations"] = m.Success ? int.Parse(m.Groups[1].Value) : 0;
            }
            catch (Exception ex) { LogCatch("DesignHealthReport.Compile", ex); }

            return DesignJson.ToJson(report);
        }

        private static JObject ParseJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try { return JObject.Parse(json); } catch { return null; }
        }

        private static Dictionary<string, object> GroupUnrouted(List<Dictionary<string, object>> unrouted)
        {
            var byNet = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in unrouted)
            {
                string net = r.TryGetValue("Net", out object v) && v != null ? v.ToString() : "";
                if (string.IsNullOrEmpty(net)) continue;
                byNet[net] = byNet.TryGetValue(net, out int c) ? c + 1 : 1;
            }
            var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            foreach (var kvp in byNet.OrderByDescending(k => k.Value))
            {
                if (result.Count >= 20) break;
                result[kvp.Key] = kvp.Value;
            }
            return result;
        }

        /// <summary>
        /// Detects overlapping PCB components. gap_mm: minimum allowed gap between
        /// component bodies (0 = strict intersection). Only same-layer components are
        /// compared. Returns checked/overlap counts and per-pair overlap extents.
        /// </summary>
        public static string PcbComponentOverlaps(double gap_mm = 0)
        {
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            var comps = new List<CompRect>();
            ForEachComponent(board, "PcbComponentOverlaps.Collect", comp =>
            {
                var r = ComponentRectMm(comp);
                if (r == null) return true;
                string des = "";
                try { des = comp.GetState_Name().GetState_Text(); } catch (Exception ex) { Catch.Log(ex); }
                if (string.IsNullOrEmpty(des)) return true;
                r.Designator = des;
                try { r.Layer = LayerShortName((TV6_Layer)comp.Internal_GetState_Layer()); } catch (Exception ex) { Catch.Log(ex); }
                comps.Add(r);
                return true;
            });

            double gap = Math.Max(0, gap_mm);
            var overlaps = new List<Dictionary<string, object>>();
            for (int i = 0; i < comps.Count; i++)
            {
                for (int j = i + 1; j < comps.Count; j++)
                {
                    var a = comps[i];
                    var b = comps[j];
                    if (string.Equals(a.Layer, b.Layer, StringComparison.OrdinalIgnoreCase)
                        && a.X1 - gap < b.X2 && a.X2 + gap > b.X1
                        && a.Y1 - gap < b.Y2 && a.Y2 + gap > b.Y1)
                    {
                        double ovx = Math.Min(a.X2, b.X2) - Math.Max(a.X1, b.X1);
                        double ovy = Math.Min(a.Y2, b.Y2) - Math.Max(a.Y1, b.Y1);
                        overlaps.Add(new Dictionary<string, object>
                        {
                            ["A"] = a.Designator,
                            ["B"] = b.Designator,
                            ["Layer"] = a.Layer,
                            ["GapBelow_mm"] = Math.Round(gap, 3),
                            ["OverlapX_mm"] = Math.Round(Math.Max(0, ovx), 3),
                            ["OverlapY_mm"] = Math.Round(Math.Max(0, ovy), 3)
                        });
                    }
                }
            }

            return DesignJson.ToJson(new Dictionary<string, object>
            {
                ["checked"] = comps.Count,
                ["overlap_count"] = overlaps.Count,
                ["overlaps"] = overlaps
            });
        }

        private sealed class CompRect
        {
            public string Designator;
            public string Layer;
            public double X1, Y1, X2, Y2;
        }

        private static CompRect ComponentRectMm(IPCB_Component comp)
        {
            try
            {
                PCB.CoordRect cr = PCB.IPCB_ComponentHelper.BoundingRectangleNoNameComment(comp);
                if (cr != null)
                    return new CompRect { X1 = CoordToMMs(cr.X1), Y1 = CoordToMMs(cr.Y1), X2 = CoordToMMs(cr.X2), Y2 = CoordToMMs(cr.Y2) };
            }
            catch (Exception ex) { LogCatch("ComponentRectMm.BBoxHelper", ex); }
            try
            {
                ICoordRect bbox = comp.Internal_BoundingRectangleNoNameComment();
                if (bbox != null)
                    return new CompRect { X1 = CoordToMMs(bbox.GetX1()), Y1 = CoordToMMs(bbox.GetY1()), X2 = CoordToMMs(bbox.GetX2()), Y2 = CoordToMMs(bbox.GetY2()) };
            }
            catch (Exception ex) { LogCatch("ComponentRectMm.BBox", ex); }
            return null;
        }

        /// <summary>
        /// Unrouted connections grouped per net with counts, most-work-first. Use to
        /// plan routing order (compare with pcb_net_topology per net).
        /// </summary>
        public static string PcbUnroutedSummary()
        {
            IPCB_Board board = GetCurrentBoard();
            if (board == null) return "Error: no PCB board open.";

            var byNet = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            int total = 0;
            ForEachPcbObject(board, PCB.TObjectId.eFromToObject, "PcbUnroutedSummary.FromTo", prim =>
            {
                var ft = prim as IPCB_FromTo;
                if (ft == null) return true;
                string net = "";
                try { net = IPCB_FromToHelper.GetNet(ft)?.GetState_Name() ?? ""; } catch (Exception ex) { Catch.Log(ex); }
                if (string.IsNullOrEmpty(net)) return true;
                byNet[net] = byNet.TryGetValue(net, out int c) ? c + 1 : 1;
                total++;
                return true;
            });

            var nets = new List<Dictionary<string, object>>();
            foreach (var kvp in byNet.OrderByDescending(k => k.Value))
                nets.Add(new Dictionary<string, object> { ["Net"] = kvp.Key, ["Unrouted"] = kvp.Value });

            return DesignJson.ToJson(new Dictionary<string, object>
            {
                ["total_unrouted"] = total,
                ["nets_with_unrouted"] = nets.Count,
                ["nets"] = nets
            });
        }

        /// <summary>
        /// Cross-checks the schematic BOM against the PCB placement: designators that
        /// exist on only one side and footprint mismatches for common designators.
        /// </summary>
        public static string PcbBomAlignment()
        {
            var bom = CollectBom(null);
            if (bom.Count == 0) return "Error: no schematic components found.";

            var sch = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in bom)
                if (!sch.ContainsKey(r.Designator)) sch[r.Designator] = r.Footprint;

            var pcb = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            ForEachComponent(board, "PcbBomAlignment", comp =>
            {
                string des = "";
                try { des = comp.GetState_Name().GetState_Text(); } catch (Exception ex) { Catch.Log(ex); }
                if (string.IsNullOrEmpty(des)) return true;
                string fp = "";
                try { fp = comp.GetState_Pattern() ?? ""; } catch (Exception ex) { Catch.Log(ex); }
                if (!pcb.ContainsKey(des)) pcb[des] = fp;
                return true;
            });

            var onSchNotPcb = new List<string>();
            var onPcbNotSch = new List<string>();
            var mismatches = new List<Dictionary<string, object>>();
            foreach (var kvp in sch)
                if (!pcb.ContainsKey(kvp.Key)) onSchNotPcb.Add(kvp.Key);
            foreach (var kvp in pcb)
            {
                if (!sch.ContainsKey(kvp.Key)) { onPcbNotSch.Add(kvp.Key); continue; }
                string a = NormalizeFp(sch[kvp.Key]);
                string b = NormalizeFp(kvp.Value);
                if (!string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) && !string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
                    mismatches.Add(new Dictionary<string, object>
                    {
                        ["Designator"] = kvp.Key,
                        ["SchematicFootprint"] = sch[kvp.Key],
                        ["PcbFootprint"] = kvp.Value
                    });
            }

            return DesignJson.ToJson(new Dictionary<string, object>
            {
                ["SchematicComponents"] = sch.Count,
                ["PcbComponents"] = pcb.Count,
                ["OnSchematicNotPcb"] = onSchNotPcb,
                ["OnPcbNotSchematic"] = onPcbNotSch,
                ["FootprintMismatches"] = mismatches,
                ["IssueCount"] = onSchNotPcb.Count + onPcbNotSch.Count + mismatches.Count
            });
        }

        private static string NormalizeFp(string fp)
        {
            if (string.IsNullOrEmpty(fp)) return "";
            return Regex.Replace(fp.Trim(), @"\s+", "").ToLowerInvariant();
        }
    }
}
