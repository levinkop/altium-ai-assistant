using System;
using System.Collections.Generic;
using PCB;

namespace AI.Assistant
{
    /// <summary>
    /// Semi-automatic routing tools. Altium's autorouter has no public SDK API, so these
    /// tools give the agent "routing hands": net topology analysis, waypoint routing with
    /// automatic vias, SMD fanout, length reports, diff-pair routing and cleanup.
    /// The agent plans the strategy (order, layers, widths from design rules).
    /// </summary>
    public static partial class AltiumHelper
    {
        /// <summary>
        /// Net topology for routing planning: pads of the net (designator.pad, position mm,
        /// layer, SMD flag) and the count of already routed track segments.
        /// </summary>
        public static string PcbNetTopology(string netName)
        {
            if (string.IsNullOrWhiteSpace(netName)) return "Error: netName is required.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            IPCB_Net net = FindNet(board, netName);
            if (net == null) return "Error: net '" + netName + "' not found on the board.";

            var pads = new List<Dictionary<string, object>>();
            int tracks = 0, vias = 0;
            ForEachPcbObject(board, PCB.TObjectId.ePadObject, "PcbNetTopology.Pads", prim =>
            {
                var pad = prim as IPCB_Pad;
                if (pad == null || !string.Equals(NetNameOf(pad), netName, StringComparison.OrdinalIgnoreCase)) return true;
                pads.Add(new Dictionary<string, object>
                {
                    ["Pad"] = DescribePad(pad),
                    ["X_mm"] = CoordToMMs(pad.GetState_XLocation()),
                    ["Y_mm"] = CoordToMMs(pad.GetState_YLocation()),
                    ["SMD"] = SafeBool(() => pad.IsSurfaceMount()),
                    ["Layer"] = LayerNameOf(pad)
                });
                return true;
            });
            ForEachPcbObject(board, PCB.TObjectId.eTrackObject, "PcbNetTopology.Tracks", prim =>
            {
                if (string.Equals(NetNameOf(prim), netName, StringComparison.OrdinalIgnoreCase)) tracks++;
                return true;
            });
            ForEachPcbObject(board, PCB.TObjectId.eViaObject, "PcbNetTopology.Vias", prim =>
            {
                if (string.Equals(NetNameOf(prim), netName, StringComparison.OrdinalIgnoreCase)) vias++;
                return true;
            });

            return DesignJson.ToJson(new Dictionary<string, object>
            {
                ["Net"] = netName,
                ["Pads"] = pads,
                ["PadCount"] = pads.Count,
                ["TrackSegments"] = tracks,
                ["ViaCount"] = vias,
                ["FullyUnrouted"] = tracks == 0
            });
        }

        /// <summary>
        /// Routes a net along waypoints. waypoints: JSON array of [x,y] or [x,y,"Layer"]
        /// (mm). When the layer changes between consecutive points a via is inserted.
        /// width_mm: track width. Layer names: Top, Bottom, MidLayer1..16.
        /// </summary>
        public static string RouteNet(string netName, string waypoints, double width_mm = 0.25)
        {
            if (string.IsNullOrWhiteSpace(netName)) return "Error: netName is required.";
            if (double.IsNaN(width_mm) || double.IsInfinity(width_mm) || width_mm <= 0)
                return "Error: width_mm must be finite and positive.";
            if (!TryParseRouteWaypoints(waypoints, out List<double[]> pts, out List<string> layers, out string parseError))
                return "Error: " + parseError;

            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            if (FindNet(board, netName) == null) return "Error: net '" + netName + "' not found on the board.";

            foreach (string layerName in new HashSet<string>(layers, StringComparer.OrdinalIgnoreCase))
            {
                if (!PcbLayerExists(board, layerName, out IPCB_LayerObject activeLayer))
                    return "Error: routing layer '" + layerName + "' is not in the board stack.";
            }

            return WithPcbEdit(board, () =>
            {
                int tracks = 0, vias = 0;
                string curLayer = layers[0] ?? "Top";
                for (int i = 0; i + 1 < pts.Count; i++)
                {
                    string nextLayer = layers[i + 1] ?? curLayer;
                    var a = new Dictionary<string, object>
                    {
                        ["layer"] = curLayer,
                        ["width_mm"] = width_mm,
                        ["net"] = netName,
                        ["points"] = new List<object>
                        {
                            new List<object> { pts[i][0], pts[i][1] },
                            new List<object> { pts[i + 1][0], pts[i + 1][1] }
                        }
                    };
                    if (pts[i][0] != pts[i + 1][0] || pts[i][1] != pts[i + 1][1])
                    {
                        ToolResult tr = PcbAddTrackCore(a);
                        if (!tr.Ok) return tr + " Inspect partial route: " + tracks + " segments, " + vias + " vias created.";
                        tracks++;
                    }

                    if (!string.Equals(curLayer, nextLayer, StringComparison.OrdinalIgnoreCase))
                    {
                        ToolResult vr = PcbAddViaCore(new Dictionary<string, object>
                        {
                            ["x_mm"] = pts[i + 1][0],
                            ["y_mm"] = pts[i + 1][1],
                            ["net"] = netName
                        });
                        if (!vr.Ok) return vr + " Inspect partial route: " + tracks + " segments, " + vias + " vias created.";
                        vias++;
                        curLayer = nextLayer;
                    }
                }
                return "Created route geometry for " + netName + ": " + tracks + " segments, " + vias +
                    " through vias. Connectivity, clearances and pad endpoints require verification.";
            });
        }

        private static bool TryParseRouteWaypoints(string json, out List<double[]> points, out List<string> layers, out string error)
        {
            points = new List<double[]>();
            layers = new List<string>();
            error = "waypoints must contain at least two [x,y] or [x,y,signalLayer] points with finite coordinates.";
            try
            {
                var raw = Newtonsoft.Json.Linq.JArray.Parse(json ?? "[]");
                if (raw.Count < 2) return false;
                string currentLayer = "TopLayer";
                foreach (var item in raw)
                {
                    if (!(item is Newtonsoft.Json.Linq.JArray pair) || pair.Count < 2 || pair.Count > 3 ||
                        !TryPointCoordinate(pair[0], out double x) || !TryPointCoordinate(pair[1], out double y)) return false;
                    if (pair.Count == 3)
                    {
                        if (pair[2].Type != Newtonsoft.Json.Linq.JTokenType.String ||
                            !TryResolveLayer(pair[2].ToString(), out TV6_Layer layer)) return false;
                        currentLayer = LayerShortName(layer);
                        if (layer != TV6_Layer.eV6_TopLayer && layer != TV6_Layer.eV6_BottomLayer &&
                            !currentLayer.StartsWith("MidLayer", StringComparison.Ordinal)) return false;
                    }
                    points.Add(new[] { x, y });
                    layers.Add(currentLayer);
                }
                error = null;
                return true;
            }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// Fans out SMD pads of a component: short track on the pad's layer + via at the
        /// end (direction: away from the component center). Skips pads without a net and
        /// through-hole pads. viaSize_mm/viaHole_mm set the via geometry.
        /// </summary>
        public static string RouteFanout(string designator, double escape_mm = 2.5, double viaSize_mm = 0.8, double viaHole_mm = 0.4)
        {
            if (string.IsNullOrWhiteSpace(designator)) return "Error: designator is required.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            IPCB_Component comp = FindPcbComponent(board, designator);
            if (comp == null) return "Error: component '" + designator + "' not found on the PCB.";

            double cx = CoordToMMs(comp.GetState_XLocation());
            double cy = CoordToMMs(comp.GetState_YLocation());

            var targets = new List<IPCB_Pad>();
            ForEachPcbObject(board, PCB.TObjectId.ePadObject, "RouteFanout.Collect", prim =>
            {
                var pad = prim as IPCB_Pad;
                if (pad == null) return true;
                bool isOurs;
                try
                {
                    var owner = IPCB_PrimitiveHelper.GetState_Component(pad);
                    isOurs = owner != null && ReferenceEquals(owner, comp);
                }
                catch { isOurs = false; }
                if (!isOurs) return true;
                if (!SafeBool(() => pad.IsSurfaceMount())) return true;
                if (string.IsNullOrEmpty(NetNameOf(pad))) return true;
                targets.Add(pad);
                return true;
            });

            if (targets.Count == 0) return "No SMD pads with nets found on " + designator + " (nothing to fan out).";

            return WithPcbEdit(board, () =>
            {
                int done = 0, failed = 0;
                foreach (var pad in targets)
                {
                    string netName = NetNameOf(pad);
                    string layer = LayerNameOf(pad);
                    double px = CoordToMMs(pad.GetState_XLocation());
                    double py = CoordToMMs(pad.GetState_YLocation());
                    double dx = px - cx, dy = py - cy;
                    double len = Math.Sqrt(dx * dx + dy * dy);
                    if (len < 0.01) { dx = 1; dy = 0; len = 1; }
                    double ex = px + dx / len * escape_mm;
                    double ey = py + dy / len * escape_mm;
                    double width = Math.Min(CoordToMMs(pad.GetState_TopXSize()), CoordToMMs(pad.GetState_TopYSize()));
                    if (width <= 0.05) width = 0.25;

                    ToolResult tr = PcbAddTrackCore(new Dictionary<string, object>
                    {
                        ["layer"] = layer,
                        ["width_mm"] = width,
                        ["net"] = netName,
                        ["points"] = new List<object>
                        {
                            new List<object> { px, py },
                            new List<object> { ex, ey }
                        }
                    });
                    if (tr.IsError) { failed++; continue; }
                    ToolResult vr = PcbAddViaCore(new Dictionary<string, object>
                    {
                        ["x_mm"] = ex,
                        ["y_mm"] = ey,
                        ["size_mm"] = viaSize_mm,
                        ["hole_mm"] = viaHole_mm,
                        ["net"] = netName
                    });
                    if (tr.IsError || vr.IsError)
                        failed++;
                    else done++;
                }
                return (failed > 0 ? "Error: partial fanout; " : "Fanout of " + designator + ": ") + done + " pads escaped" + (failed > 0 ? ", " + failed + " failed. Inspect partial changes before retrying" : "") + ".";
            });
        }

        /// <summary>
        /// Length report for a net: routed copper length (mm), via count, unrouted
        /// connection count. Use before/after length tuning.
        /// </summary>
        public static string PcbLengthReport(string netName)
        {
            if (string.IsNullOrWhiteSpace(netName)) return "Error: netName is required.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            double routed = 0;
            int segments = 0, vias = 0, unrouted = 0;
            ForEachPcbObject(board, PCB.TObjectId.eTrackObject, "PcbLengthReport.Tracks", prim =>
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
            ForEachPcbObject(board, PCB.TObjectId.eViaObject, "PcbLengthReport.Vias", prim =>
            {
                if (string.Equals(NetNameOf(prim), netName, StringComparison.OrdinalIgnoreCase)) vias++;
                return true;
            });
            ForEachPcbObject(board, PCB.TObjectId.eFromToObject, "PcbLengthReport.FromTo", prim =>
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

            return DesignJson.ToJson(new Dictionary<string, object>
            {
                ["Net"] = netName,
                ["RoutedLength_mm"] = Math.Round(routed, 3),
                ["RoutedLength_mils"] = Math.Round(routed * 39.37007874, 2),
                ["TrackSegments"] = segments,
                ["ViaCount"] = vias,
                ["UnroutedConnections"] = unrouted
            });
        }

        /// <summary>
        /// Routes a differential pair along shared waypoints: both nets in parallel,
        /// separated by width_mm + gap_mm (edge clearance). pairName from pcb_list_diff_pairs.
        /// Only straight centerlines are supported; bends need independently planned routes.
        /// </summary>
        public static string RouteDiffPair(string pairName, string waypoints, double width_mm = 0.2, double gap_mm = 0.2)
        {
            if (string.IsNullOrWhiteSpace(pairName)) return "Error: pairName is required.";
            if (double.IsNaN(width_mm) || double.IsInfinity(width_mm) || width_mm <= 0 ||
                double.IsNaN(gap_mm) || double.IsInfinity(gap_mm) || gap_mm <= 0)
                return "Error: width_mm and gap_mm must be finite and positive.";
            var centerline = ParsePoints(new Dictionary<string, object> { ["points"] = waypoints });
            if (centerline == null || centerline.Count != 2)
                return "Error: differential pair routing supports exactly two centerline points. Plan bends and pad escapes separately with route_net and verify spacing with DRC.";
            if (centerline[0][0] == centerline[1][0] && centerline[0][1] == centerline[1][1])
                return "Error: differential pair centerline must have nonzero length.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            IPCB_DifferentialPair pair = null;
            ForEachPcbObject(board, PCB.TObjectId.eDifferentialPairObject, "RouteDiffPair.Find", prim =>
            {
                var dp = prim as IPCB_DifferentialPair;
                if (dp != null && string.Equals(SafeStr(() => dp.GetState_Name()), pairName, StringComparison.OrdinalIgnoreCase))
                {
                    pair = dp;
                    return false;
                }
                return true;
            });
            if (pair == null) return "Error: differential pair '" + pairName + "' not found. Create it in Altium or check pcb_list_diff_pairs.";

            string posNet = "", negNet = "";
            try { posNet = (pair.Internal_GetState_PositiveNet() as IPCB_Net)?.GetState_Name() ?? ""; } catch (Exception ex) { Catch.Log(ex); }
            try { negNet = (pair.Internal_GetState_NegativeNet() as IPCB_Net)?.GetState_Name() ?? ""; } catch (Exception ex) { Catch.Log(ex); }
            if (string.IsNullOrEmpty(posNet) || string.IsNullOrEmpty(negNet))
                return "Error: pair '" + pairName + "' has no positive/negative nets assigned.";

            var pts = centerline;

            // Offset each polyline point perpendicular to the local segment direction.
            var posPts = new List<object>();
            var negPts = new List<object>();
            for (int i = 0; i < pts.Count; i++)
            {
                double dx = pts[1][0] - pts[0][0], dy = pts[1][1] - pts[0][1];
                double len = Math.Sqrt(dx * dx + dy * dy);
                double nx = -dy / len * (width_mm + gap_mm) / 2.0, ny = dx / len * (width_mm + gap_mm) / 2.0;
                posPts.Add(new List<object> { pts[i][0] + nx, pts[i][1] + ny });
                negPts.Add(new List<object> { pts[i][0] - nx, pts[i][1] - ny });
            }

            string r1 = RouteNet(posNet, Newtonsoft.Json.JsonConvert.SerializeObject(posPts), width_mm);
            if (ToolResult.From(r1).IsError) return r1;
            string r2 = RouteNet(negNet, Newtonsoft.Json.JsonConvert.SerializeObject(negPts), width_mm);
            if (ToolResult.From(r2).IsError) return r2;
            return "Routed diff pair '" + pairName + "' (" + posNet + "/" + negNet + "): " + r1 + " " + r2;
        }

        /// <summary>
        /// Removes zero-length tracks and duplicate (stacked) track segments.
        /// net: optional, limits cleanup to one net. Returns removed counts.
        /// </summary>
        public static string RouteCleanup(string net = null)
        {
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            var victims = new List<IPCB_Primitive>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            ForEachPcbObject(board, PCB.TObjectId.eTrackObject, "RouteCleanup", prim =>
            {
                var t = prim as IPCB_Track;
                if (t == null) return true;
                if (!string.IsNullOrWhiteSpace(net) && !string.Equals(NetNameOf(t), net, StringComparison.OrdinalIgnoreCase)) return true;
                int x1 = t.GetState_X1(), y1 = t.GetState_Y1(), x2 = t.GetState_X2(), y2 = t.GetState_Y2();
                if (x1 == x2 && y1 == y2) { victims.Add(t); return true; }
                string identity = "," + t.Internal_GetState_Layer() + "," + t.GetState_Width() + "," + NetNameOf(t);
                string key = x1 + "," + y1 + "," + x2 + "," + y2 + identity;
                string keyRev = x2 + "," + y2 + "," + x1 + "," + y1 + identity;
                if (seen.Contains(key) || seen.Contains(keyRev)) { victims.Add(t); return true; }
                seen.Add(key);
                return true;
            });

            if (victims.Count == 0) return "Nothing to clean up.";
            return WithPcbEdit(board, () =>
            {
                foreach (var v in victims)
                {
                    try { board.RemovePCBObject(v); } catch (Exception ex) { LogCatch("RouteCleanup.Remove", ex); }
                }
                return "Removed " + victims.Count + " zero-length/duplicate track segments.";
            });
        }
    }
}
