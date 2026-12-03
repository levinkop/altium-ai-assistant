extern alias SDKInterfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using DXP;
using PCB;
using SCH;

namespace AI.Assistant
{
    /// <summary>
    /// End-to-end design workflow tools: board outline definition, net creation,
    /// silkscreen text, schematic annotation and the schematic-to-PCB netlist import.
    /// Coordinates in mm; every public static method with simple parameters is
    /// auto-registered as an MCP tool by <see cref="SdkToolGenerator"/>.
    /// </summary>
    public static partial class AltiumHelper
    {
        // ------------------------------------------------------------------ board outline

        /// <summary>
        /// Sets the PCB board outline. Pass a rectangle (width_mm x height_mm, optionally
        /// centered at center_x_mm/center_y_mm) or a custom polygon via points = JSON array
        /// of [x, y] mm (at least 3 vertices, in order around the shape). Coordinates are
        /// relative to the board origin. Rebuilds the board
        /// shape so copper, pours and the outline itself respect the new geometry.
        /// </summary>
        public static string PcbSetBoardOutline(double width_mm = 0, double height_mm = 0, double center_x_mm = 0, double center_y_mm = 0, string points = null)
        {
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            var verts = new List<double[]>();
            if (!string.IsNullOrWhiteSpace(points))
            {
                var parsed = ParsePointsJson(points);
                if (parsed == null) return "Error: points must be a JSON array of [x,y] mm pairs.";
                if (parsed.Count < 3) return "Error: board outline needs at least 3 vertices.";
                verts = parsed;
            }
            else
            {
                if (width_mm <= 0 || height_mm <= 0)
                    return "Error: provide width_mm + height_mm (rectangle) or points (polygon).";
                double hx = width_mm / 2.0, hy = height_mm / 2.0;
                if (center_x_mm == 0 && center_y_mm == 0)
                {
                    center_x_mm = hx;
                    center_y_mm = hy;
                }
                verts.Add(new[] { center_x_mm - hx, center_y_mm - hy });
                verts.Add(new[] { center_x_mm + hx, center_y_mm - hy });
                verts.Add(new[] { center_x_mm + hx, center_y_mm + hy });
                verts.Add(new[] { center_x_mm - hx, center_y_mm + hy });
            }

            if (verts.Count > 3 && verts[0][0] == verts[verts.Count - 1][0] && verts[0][1] == verts[verts.Count - 1][1])
                verts.RemoveAt(verts.Count - 1);
            double originX = CoordToMMs(board.GetState_XOrigin());
            double originY = CoordToMMs(board.GetState_YOrigin());
            foreach (var vertex in verts)
            {
                vertex[0] += originX;
                vertex[1] += originY;
            }
            string invalidOutline = ValidateBoardOutline(verts);
            if (invalidOutline != null) return "Error: " + invalidOutline;

            return WithPcbEdit(board, () =>
            {
                object outlineObj = board.Internal_GetState_BoardOutline();
                if (outlineObj == null)
                    outlineObj = board.Internal_CreateBoardOutline();
                if (outlineObj == null) return "Error: could not create or access the board outline.";

                var poly = outlineObj as IPCB_Polygon;
                if (poly == null) return "Error: board outline is not a polygon primitive.";

                poly.SetState_PointCount(verts.Count);
                for (int i = 0; i < verts.Count; i++)
                {
                    var seg = new PolySegment();
                    seg.Data = new SPolySegment
                    {
                        Kind = TPolySegmentType.ePolySegmentLine,
                        Vx = MMsToCoord(verts[i][0]),
                        Vy = MMsToCoord(verts[i][1])
                    };
                    IPCB_PolygonHelper.SetState_Segments(poly, i, seg);
                }

                poly.Rebuild();
                board.UpdateBoardOutline();
                var actual = PcbGetOutlineVertices();
                if (actual.Count != verts.Count)
                    return "Error: board outline verification failed: expected " + verts.Count + " vertices, read " + actual.Count + ".";
                const double tolerance = 0.002;
                foreach (var expected in verts)
                {
                    if (!actual.Any(v => Math.Abs(Convert.ToDouble(v["X_mm"]) - expected[0]) <= tolerance &&
                                         Math.Abs(Convert.ToDouble(v["Y_mm"]) - expected[1]) <= tolerance))
                        return "Error: board outline verification failed. Read pcb_get_outline_vertices for the actual geometry.";
                }
                double minX = verts.Min(v => v[0]), maxX = verts.Max(v => v[0]);
                double minY = verts.Min(v => v[1]), maxY = verts.Max(v => v[1]);
                return "Verified board outline: " + Math.Round(maxX - minX, 3) + " x " +
                    Math.Round(maxY - minY, 3) + " mm, lower-left (" + Math.Round(minX, 3) + ", " + Math.Round(minY, 3) + ") mm.";
            });
        }

        private static string ValidateBoardOutline(List<double[]> vertices)
        {
            if (vertices == null || vertices.Count < 3) return "board outline needs at least 3 vertices.";
            double area = 0;
            for (int i = 0; i < vertices.Count; i++)
            {
                var a = vertices[i];
                if (a == null || a.Length != 2 || !TryPointCoordinate(a[0], out double x) || !TryPointCoordinate(a[1], out double y))
                    return "outline coordinates must be finite and within Altium's coordinate range.";
                for (int j = 0; j < i; j++)
                    if (Math.Abs(a[0] - vertices[j][0]) < 0.00001 && Math.Abs(a[1] - vertices[j][1]) < 0.00001)
                        return "outline contains repeated vertices.";
                var b = vertices[(i + 1) % vertices.Count];
                area += a[0] * b[1] - b[0] * a[1];
            }
            if (Math.Abs(area) < 0.00000001) return "outline has zero area.";
            for (int i = 0; i < vertices.Count; i++)
            {
                var a = vertices[i];
                var b = vertices[(i + 1) % vertices.Count];
                for (int j = i + 1; j < vertices.Count; j++)
                {
                    if (j == i + 1 || (i == 0 && j == vertices.Count - 1)) continue;
                    var c = vertices[j];
                    var d = vertices[(j + 1) % vertices.Count];
                    if (Math.Max(a[0], b[0]) < Math.Min(c[0], d[0]) || Math.Max(c[0], d[0]) < Math.Min(a[0], b[0]) ||
                        Math.Max(a[1], b[1]) < Math.Min(c[1], d[1]) || Math.Max(c[1], d[1]) < Math.Min(a[1], b[1])) continue;
                    double abC = OutlineCross(a, b, c), abD = OutlineCross(a, b, d);
                    double cdA = OutlineCross(c, d, a), cdB = OutlineCross(c, d, b);
                    if (abC * abD <= 0 && cdA * cdB <= 0) return "outline has intersecting or touching nonadjacent edges.";
                }
            }
            return null;
        }

        private static double OutlineCross(double[] a, double[] b, double[] c)
        {
            return (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]);
        }

        /// <summary>Returns the current board outline vertices in mm (x/y) for verification.</summary>
        public static List<Dictionary<string, object>> PcbGetOutlineVertices()
        {
            var result = new List<Dictionary<string, object>>();
            IPCB_Board board = GetCurrentBoard();
            if (board == null) return result;

            try
            {
                object outlineObj = board.Internal_GetState_BoardOutline();
                var outline = outlineObj as IPCB_BoardOutline;
                if (outline == null) return result;

                int count = SafeInt(() => outline.GetState_PointCount());
                for (int i = 0; i < count; i++)
                {
                    PCB.IPolySegment seg = null;
                    try { seg = outline.Internal_GetState_Segments(i); } catch (Exception ex) { LogCatch("PcbGetOutlineVertices." + i, ex); }
                    if (seg == null) continue;
                    result.Add(new Dictionary<string, object>
                    {
                        ["Index"] = i,
                        ["X_mm"] = Math.Round(CoordToMMs(seg.GetVx()), 3),
                        ["Y_mm"] = Math.Round(CoordToMMs(seg.GetVy()), 3)
                    });
                }
            }
            catch (Exception ex) { LogCatch("PcbGetOutlineVertices", ex); }
            return result;
        }

        // ------------------------------------------------------------------ nets

        /// <summary>
        /// Creates a new net on the PCB board by name (e.g. for a pour or test point when
        /// the net does not exist yet). Returns an error if the net already exists.
        /// </summary>
        public static string PcbCreateNet(string netName)
        {
            if (string.IsNullOrWhiteSpace(netName)) return "Error: netName is required.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            if (FindNet(board, netName) != null) return "Error: net '" + netName + "' already exists on the board.";

            return WithPcbEdit(board, () =>
            {
                var net = (IPCB_Net)PcbCreate(PCB.TObjectId.eNetObject);
                net.SetState_Name(netName);
                board.AddPCBObject(net);
                return "Created net '" + netName + "' on the PCB.";
            });
        }

        // ------------------------------------------------------------------ silkscreen text

        /// <summary>
        /// Adds a text string on a PCB layer (default Top Overlay / silkscreen).
        /// height_mm: TTF text height; rotation in degrees (0/90/180/270). Useful for
        /// reference designators, version labels or notes on the board.
        /// </summary>
        public static string PcbAddText(string text, double x_mm, double y_mm, double height_mm = 1.5, string layer = "Top Overlay", double rotation = 0)
        {
            if (string.IsNullOrWhiteSpace(text)) return "Error: text is required.";
            if (height_mm <= 0) return "Error: height_mm must be positive.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            return WithPcbEdit(board, () =>
            {
                var t = (IPCB_Text)PcbCreate(PCB.TObjectId.eTextObject);
                t.SetState_Text(text);
                t.SetState_XLocation(MMsToCoord(x_mm));
                t.SetState_YLocation(MMsToCoord(y_mm));
                t.SetState_Rotation(rotation);
                t.SetState_UseTTFonts(true);
                t.SetState_TTFTextHeight(MMsToCoord(height_mm));
                t.SetState_TTFTextWidth(MMsToCoord(height_mm * 0.6));
                try { t.SetState_FontName("Arial"); } catch (Exception ex) { LogCatch("PcbAddText.Font", ex); }
                try { t.SetState_TextKind(0); } catch (Exception ex) { LogCatch("PcbAddText.Kind", ex); }
                t.SetState_Layer(LayerFromName(layer));
                board.AddPCBObject(t);
                return "Added text '" + text + "' at (" + x_mm + ", " + y_mm + ") mm on " + layer + ".";
            });
        }

        // ------------------------------------------------------------------ schematic annotation

        /// <summary>
        /// Annotates schematic components across all project sheets: assigns unique
        /// sequential designators to unnumbered parts (e.g. R? -&gt; R1, R2, ...). prefix
        /// limits the pass to one designator prefix (e.g. "R"). reset=true renumbers even
        /// already-numbered components of matching prefixes (in position order, left-to-right
        /// then top-to-bottom). Uses numbers already in use to avoid duplicates.
        /// </summary>
        public static string SchAnnotate(string prefix = null, bool reset = false)
        {
            var sheets = SchListSheets();
            if (sheets.Count == 0) return "Error: no schematic sheets in the project.";

            var items = new List<AnnoItem>();
            foreach (var s in sheets)
            {
                string fullPath = s.TryGetValue("FullPath", out object p) ? p?.ToString() : null;
                ISch_Document doc = GetSchDocument(fullPath, out string err);
                if (doc == null) { LogCatch("SchAnnotate." + fullPath, new Exception(err)); continue; }

                ForEachSchObject(doc, SCH.TObjectId.eSchComponent, "SchAnnotate", obj =>
                {
                    var comp = obj as SCH.ISch_Component;
                    if (comp == null) return true;
                    string des = SchDesignatorOf(comp);
                    if (string.IsNullOrEmpty(des)) return true;
                    SchLocation(comp, out double x, out double y);
                    items.Add(new AnnoItem { Designator = des, X = x, Y = y, Component = comp });
                    return true;
                });
            }
            if (items.Count == 0) return "Error: no schematic components found.";

            // Collect numbers already in use per prefix so we never create duplicates.
            // When reset=true the parts being reassigned are renumbered from 1, so their
            // current numbers must NOT be reserved (otherwise R1 -> R2, R2 -> R3, ... bumps
            // everything into a non-contiguous range). Prefixes outside a reset pass keep
            // their numbers.
            var used = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
            if (!reset)
            {
                foreach (var it in items)
                {
                    string pf = DesignatorPrefix(it.Designator);
                    if (string.IsNullOrEmpty(pf)) continue;
                    int num = DesignatorNumber(it.Designator);
                    if (!used.TryGetValue(pf, out HashSet<int> set))
                    {
                        set = new HashSet<int>();
                        used[pf] = set;
                    }
                    if (num > 0) set.Add(num);
                }
            }

            int renamed = 0;
            foreach (var grp in items.GroupBy(i => DesignatorPrefix(i.Designator), StringComparer.OrdinalIgnoreCase))
            {
                string pf = grp.Key;
                if (string.IsNullOrEmpty(pf)) continue;
                if (!string.IsNullOrWhiteSpace(prefix) && !string.Equals(pf, prefix, StringComparison.OrdinalIgnoreCase)) continue;

                used.TryGetValue(pf, out HashSet<int> usedNums);
                if (usedNums == null)
                {
                    usedNums = new HashSet<int>();
                    used[pf] = usedNums;
                }
                int next = 1;

                foreach (var it in grp.OrderBy(g => g.Y).ThenBy(g => g.X))
                {
                    bool isQuestion = it.Designator.IndexOf('?') >= 0;
                    if (!isQuestion && !reset) continue;
                    while (usedNums.Contains(next)) next++;
                    string newDes = pf + next;
                    if (string.Equals(it.Designator, newDes, StringComparison.OrdinalIgnoreCase)) continue;
                    SchSetDesignator(it.Component, newDes);
                    usedNums.Add(next);
                    renamed++;
                }
            }

            return "Annotated " + renamed + " component(s)"
                + (string.IsNullOrWhiteSpace(prefix) ? "" : " (prefix '" + prefix + "')")
                + ". Re-read with sch_list_components to verify.";
        }

        private sealed class AnnoItem
        {
            public string Designator;
            public double X;
            public double Y;
            public SCH.ISch_Component Component;
        }

        private static string DesignatorPrefix(string des)
        {
            Match m = Regex.Match(des ?? "", "^[A-Za-z]+");
            return m.Success ? m.Value : "";
        }

        private static int DesignatorNumber(string des)
        {
            Match m = Regex.Match(des ?? "", "[0-9]+$");
            int n;
            return m.Success && int.TryParse(m.Value, out n) ? n : 0;
        }

        // ------------------------------------------------------------------ schematic to PCB

        /// <summary>
        /// Updates the PCB from the schematic (netlist import). Compiles the project,
        /// opens the PCB document, then runs Altium's standard "Update PCB Document"
        /// command which applies the Engineering Change Order (adds components, nets and
        /// footprints to the board). On interactive Altium versions a confirmation dialog
        /// appears - click Validate/Execute there, or say no if the tool reports it needs
        /// confirmation. Verify afterwards with list_components / pcb_list_unrouted.
        /// </summary>
        public static string PcbUpdateFromSchematic()
        {
            try
            {
                string compile = ProjectCompile();
                if (compile.StartsWith("Error", StringComparison.OrdinalIgnoreCase))
                    return compile;

                string open = OpenPcbDocument();
                if (open.StartsWith("No PCB", StringComparison.OrdinalIgnoreCase) || ToolResult.From(open).IsError)
                    return "Error: " + open;

                int before = CountComponents(GetCurrentBoard());
                try { DXP.Utils.RunCommand("WorkspaceManager:Update", ""); }
                catch (Exception ex) { LogCatch("PcbUpdateFromSchematic.Command", ex); return "Error: update command failed: " + ex.Message; }

                return "Update PCB command dispatched. Components before command: " + before +
                    ". Completion is unverified; finish any ECO dialog in Altium, then verify components, nets and schematic/PCB alignment. Component count alone does not prove synchronization.";
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        private static List<double[]> ParsePointsJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            var a = new Dictionary<string, object> { ["points"] = json };
            return ParsePoints(a);
        }
    }
}
