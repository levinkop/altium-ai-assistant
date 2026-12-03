extern alias SDKInterfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using PCB;

namespace AI.Assistant
{
    /// <summary>
    /// PCB primitive and object editing: arcs, fills, regions/cutouts/keepouts, pads,
    /// dimensions, selection-based deletion/move, component removal and placement from a
    /// library, teardrops, blind/buried vias. Every public static method with simple
    /// parameters is auto-registered as an MCP tool by <see cref="SdkToolGenerator"/>.
    /// </summary>
    public static partial class AltiumHelper
    {
        // ------------------------------------------------------------------ contour helpers

        private static IPCB_Contour PcbMakeContour(string pointsJson, out string error)
        {
            error = null;
            var a = new Dictionary<string, object> { ["points"] = pointsJson };
            List<double[]> pts = ParsePoints(a);
            if (pts == null || pts.Count < 3) { error = "points must be a JSON array of at least 3 [x,y] mm pairs."; return null; }
            try
            {
                object srv = GetPcbServerObject();
                var contour = (IPCB_Contour)((IPCB_ServerInterface)srv).Internal_PCBContourFactory();
                if (contour == null) { error = "could not create a PCB contour."; return null; }
                foreach (double[] pt in pts)
                    contour.AddPoint(MMsToCoord(pt[0]), MMsToCoord(pt[1]));
                return contour;
            }
            catch (Exception ex) { error = ex.Message; return null; }
        }

        private static List<IPCB_Contour> PcbMakeContours(string json, out string error)
        {
            error = null;
            var result = new List<IPCB_Contour>();
            if (string.IsNullOrWhiteSpace(json)) return result;

            Newtonsoft.Json.Linq.JToken root;
            try { root = Newtonsoft.Json.Linq.JToken.Parse(json); }
            catch (Exception ex) { error = "holes JSON parse failed: " + ex.Message; return null; }

            foreach (Newtonsoft.Json.Linq.JToken poly in root.Children())
            {
                var pts = new List<double[]>();
                foreach (Newtonsoft.Json.Linq.JToken pt in poly.Children())
                {
                    var coords = pt as Newtonsoft.Json.Linq.JArray;
                    if (coords == null || coords.Count < 2) continue;
                    pts.Add(new[]
                    {
                        Convert.ToDouble(DesignJson.Plain(coords[0]), System.Globalization.CultureInfo.InvariantCulture),
                        Convert.ToDouble(DesignJson.Plain(coords[1]), System.Globalization.CultureInfo.InvariantCulture)
                    });
                }
                if (pts.Count < 3) continue;
                object srv = GetPcbServerObject();
                var contour = (IPCB_Contour)((IPCB_ServerInterface)srv).Internal_PCBContourFactory();
                if (contour == null) continue;
                foreach (double[] pt in pts) contour.AddPoint(MMsToCoord(pt[0]), MMsToCoord(pt[1]));
                result.Add(contour);
            }
            return result;
        }

        private static bool IsBottomSide(string layer)
        {
            return (layer ?? "").IndexOf("bottom", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // ------------------------------------------------------------------ arc / fill

        /// <summary>
        /// Adds an arc (circle segment) on a layer. Angles in degrees, counter-clockwise;
        /// start=0 and end=360 draws a full circle. width_mm is the line width.
        /// </summary>
        public static string PcbAddArc(string layer, double cx_mm, double cy_mm, double radius_mm, double start_deg = 0, double end_deg = 360, double width_mm = 0.2, string net = null)
        {
            if (!TryPointCoordinate(cx_mm, out _) || !TryPointCoordinate(cy_mm, out _) ||
                double.IsNaN(radius_mm) || double.IsInfinity(radius_mm) || radius_mm <= 0 ||
                double.IsNaN(width_mm) || double.IsInfinity(width_mm) || width_mm <= 0 ||
                double.IsNaN(start_deg) || double.IsInfinity(start_deg) || double.IsNaN(end_deg) || double.IsInfinity(end_deg))
                return "Error: arc coordinates and angles must be finite, and radius and width must be positive.";
            if (!TryResolveLayer(layer, out TV6_Layer arcLayer)) return "Error: unknown arc layer '" + layer + "'.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            IPCB_Net netObj = FindNet(board, net);
            if (!string.IsNullOrWhiteSpace(net) && netObj == null) return "Error: net '" + net + "' not found on the board.";

            return WithPcbEdit(board, () =>
            {
                var arc = (IPCB_Arc)PcbCreate(PCB.TObjectId.eArcObject);
                arc.SetState_CenterX(MMsToCoord(cx_mm));
                arc.SetState_CenterY(MMsToCoord(cy_mm));
                arc.SetState_Radius(MMsToCoord(radius_mm));
                arc.SetState_StartAngle(start_deg);
                arc.SetState_EndAngle(end_deg);
                arc.SetState_LineWidth(MMsToCoord(width_mm));
                arc.SetState_Layer((int)arcLayer);
                if (netObj != null) arc.SetState_Net(netObj);
                board.AddPCBObject(arc);
                return "Added arc on " + layer + " at (" + cx_mm + ", " + cy_mm + ") mm, R " + radius_mm
                    + " mm, " + start_deg + ".." + end_deg + " deg.";
            });
        }

        /// <summary>
        /// Adds a filled rectangle (copper/silkscreen fill) between two corners.
        /// rotation is in degrees around the first corner.
        /// </summary>
        public static string PcbAddFill(string layer, double x1_mm, double y1_mm, double x2_mm, double y2_mm, string net = null, double rotation = 0)
        {
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            IPCB_Net netObj = FindNet(board, net);
            if (!string.IsNullOrWhiteSpace(net) && netObj == null) return "Error: net '" + net + "' not found on the board.";

            return WithPcbEdit(board, () =>
            {
                var fill = (IPCB_Fill)PcbCreate(PCB.TObjectId.eFillObject);
                int x = MMsToCoord(Math.Min(x1_mm, x2_mm));
                int y = MMsToCoord(Math.Min(y1_mm, y2_mm));
                fill.SetState_LocationX(x);
                fill.SetState_LocationY(y);
                fill.SetState_Width(MMsToCoord(Math.Abs(x2_mm - x1_mm)));
                fill.SetState_Length(MMsToCoord(Math.Abs(y2_mm - y1_mm)));
                try { fill.SetState_Rotation(rotation); } catch (Exception ex) { Catch.Log(ex); }
                fill.SetState_Layer(LayerFromName(layer));
                if (netObj != null) fill.SetState_Net(netObj);
                board.AddPCBObject(fill);
                return "Added fill on " + layer + " (" + Math.Abs(x2_mm - x1_mm) + " x " + Math.Abs(y2_mm - y1_mm) + " mm).";
            });
        }

        // ------------------------------------------------------------------ regions / cutouts / keepouts

        /// <summary>
        /// Adds a region (solid copper/board shape/keepout). cutout=true creates a board
        /// cutout (hole in the board). points: 3+ [x,y] mm pairs, holes: optional JSON array
        /// of polygons [[[x,y],...],...] for cutouts inside the region.
        /// Example: {"layer": "Top", "points": "[[0,0],[10,0],[10,10],[0,10]]", "net": "GND"}.
        /// </summary>
        public static string PcbAddRegion(string layer, string points, string net = null, string holes = null, bool cutout = false)
        {
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            IPCB_Contour outer = PcbMakeContour(points, out err);
            if (outer == null) return "Error: " + err;
            List<IPCB_Contour> holeContours = PcbMakeContours(holes, out err);
            if (holeContours == null) return "Error: " + err;
            IPCB_Net netObj = FindNet(board, net);
            if (!string.IsNullOrWhiteSpace(net) && netObj == null) return "Error: net '" + net + "' not found on the board.";

            return WithPcbEdit(board, () =>
            {
                object srv = GetPcbServerObject();
                var region = (IPCB_Region)PcbCreate(PCB.TObjectId.eRegionObject);
                try { region.SetState_Kind((int)(cutout ? PCB.TRegionKind.eRegionKind_BoardCutout : PCB.TRegionKind.eRegionKind_Copper)); }
                catch (Exception ex) { LogCatch("PcbAddRegion.Kind", ex); }

                if (holeContours.Count > 0)
                {
                    object gpObj = ((IPCB_ServerInterface)srv).Internal_PCBGeometricPolygonFactory();
                    var gp = gpObj as IPCB_GeometricPolygon;
                    if (gp == null) return "Error: could not create the region geometry.";
                    gp.Internal_AddContour(outer);
                    foreach (IPCB_Contour hole in holeContours)
                        gp.Internal_AddContourIsHole(hole, true);
                    region.SetGeometricPolygon(gp);
                }
                else region.SetOutlineContour(outer);

                if (cutout)
                {
                    // Board cutouts are identified by their region kind; the layer is
                    // managed by Altium (Board Cutout), so it is left untouched.
                    try { region.SetState_Used(true); } catch (Exception ex) { Catch.Log(ex); }
                }
                else
                {
                    region.SetState_Layer(LayerFromName(layer));
                    if (netObj != null) region.SetState_Net(netObj);
                }

                board.AddPCBObject(region);
                if (cutout)
                {
                    try { board.UpdateBoardOutline(); } catch (Exception ex) { LogCatch("PcbAddRegion.UpdateOutline", ex); }
                }
                return "Added " + (cutout ? "board cutout" : "region on " + layer)
                    + " with " + holeContours.Count + " hole(s).";
            });
        }

        /// <summary>
        /// Adds a keepout region on a layer: copper primitives/pours are not allowed inside.
        /// points: 3+ [x,y] mm pairs.
        /// </summary>
        public static string PcbAddKeepout(string layer, string points, string net = null)
        {
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            IPCB_Contour contour = PcbMakeContour(points, out err);
            if (contour == null) return "Error: " + err;

            return WithPcbEdit(board, () =>
            {
                var region = (IPCB_Region)PcbCreate(PCB.TObjectId.eRegionObject);
                try { region.SetState_Kind((int)PCB.TRegionKind.eRegionKind_Cutout); } catch (Exception ex) { Catch.Log(ex); }
                region.SetOutlineContour(contour);
                region.SetState_Layer(LayerFromName(layer));
                try { region.SetState_IsKeepout(true); } catch (Exception ex) { Catch.Log(ex); }
                board.AddPCBObject(region);
                return "Added keepout region on " + layer + ".";
            });
        }

        /// <summary>
        /// Adds a pad. shape: rect|round|octagon (default rect). hole_mm &gt; 0 creates a
        /// through-hole pad on the multi-layer; otherwise an SMD pad on the given layer.
        /// layer: top|bottom (SMD only). rotation in degrees.
        /// </summary>
        public static string PcbAddPad(string name, double x_mm, double y_mm, double size_x_mm, double size_y_mm,
            double hole_mm = 0, string shape = "rect", string net = null, double rotation = 0, string layer = "top")
        {
            if (size_x_mm <= 0 || size_y_mm <= 0) return "Error: pad sizes must be positive.";
            if (hole_mm < 0 || hole_mm >= Math.Min(size_x_mm, size_y_mm)) return "Error: hole_mm must be >= 0 and smaller than the pad size.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            IPCB_Net netObj = FindNet(board, net);
            if (!string.IsNullOrWhiteSpace(net) && netObj == null) return "Error: net '" + net + "' not found on the board.";

            return WithPcbEdit(board, () =>
            {
                var pad = (IPCB_Pad)PcbCreate(PCB.TObjectId.ePadObject);
                pad.SetState_Name(name ?? "");
                pad.SetState_XLocation(MMsToCoord(x_mm));
                pad.SetState_YLocation(MMsToCoord(y_mm));
                int sx = MMsToCoord(size_x_mm), sy = MMsToCoord(size_y_mm);
                pad.SetState_TopXSize(sx); pad.SetState_TopYSize(sy);
                pad.SetState_MidXSize(sx); pad.SetState_MidYSize(sy);
                pad.SetState_BotXSize(sx); pad.SetState_BotYSize(sy);
                int sh = PadShapeOf(shape);
                pad.SetState_TopShape(sh);
                pad.SetState_MidShape(sh);
                pad.SetState_BotShape(sh);
                try { pad.SetState_Rotation(rotation); } catch (Exception ex) { Catch.Log(ex); }

                if (hole_mm > 0.0001)
                {
                    pad.SetState_HoleSize(MMsToCoord(hole_mm));
                    pad.SetState_Layer((int)TV6_Layer.eV6_MultiLayer);
                }
                else
                {
                    pad.SetState_HoleSize(0);
                    pad.SetState_Layer(LayerFromName(layer));
                }
                if (netObj != null) pad.SetState_Net(netObj);
                board.AddPCBObject(pad);
                return "Added pad '" + (name ?? "") + "' at (" + x_mm + ", " + y_mm + ") mm ("
                    + (hole_mm > 0 ? "THT " + hole_mm + " mm" : "SMD " + layer) + ").";
            });
        }

        private static int PadShapeOf(string shape)
        {
            switch ((shape ?? "rect").Trim().ToLowerInvariant())
            {
                case "round": case "circle": return 1;   // TShape.eRounded
                case "octagon": case "octagonal": return 3;
                default: return 2;                       // TShape.eRectangular
            }
        }

        // ------------------------------------------------------------------ dimensions / teardrops

        /// <summary>
        /// Adds a linear dimension between two points on a drawing/mechanical layer.
        /// text: optional override for the measured text (empty = Altium computes it).
        /// </summary>
        public static string PcbAddDimension(string layer, double x1_mm, double y1_mm, double x2_mm, double y2_mm, string text = null)
        {
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            return WithPcbEdit(board, () =>
            {
                var dim = (IPCB_Dimension)PcbCreate(PCB.TObjectId.eDimensionObject);
                try { dim.SetState_DimensionKind((int)PCB.TDimensionKind.eLinearDimension); } catch (Exception ex) { Catch.Log(ex); }
                int refs = 0;
                try
                {
                    var r1 = new DimensionReference();
                    try { r1.Point = new SCoordPoint { X = MMsToCoord(x1_mm), Y = MMsToCoord(y1_mm) }; }
                    catch { r1.Data = new SDimensionReference { Point = new SCoordPoint { X = MMsToCoord(x1_mm), Y = MMsToCoord(y1_mm) } }; }
                    var r2 = new DimensionReference();
                    try { r2.Point = new SCoordPoint { X = MMsToCoord(x2_mm), Y = MMsToCoord(y2_mm) }; }
                    catch { r2.Data = new SDimensionReference { Point = new SCoordPoint { X = MMsToCoord(x2_mm), Y = MMsToCoord(y2_mm) } }; }
                    dim.References_Add(r1);
                    dim.References_Add(r2);
                    refs = 2;
                }
                catch (Exception ex) { LogCatch("PcbAddDimension.References", ex); }
                try { dim.SetState_X1Location(MMsToCoord(x1_mm)); dim.SetState_Y1Location(MMsToCoord(y1_mm)); } catch (Exception ex) { Catch.Log(ex); }
                try { if (!string.IsNullOrWhiteSpace(text)) dim.SetState_TextValue(Convert.ToDouble(text, System.Globalization.CultureInfo.InvariantCulture)); } catch (Exception ex) { Catch.Log(ex); }
                dim.SetState_Layer(LayerFromName(layer));
                board.AddPCBObject(dim);
                return "Added linear dimension on " + layer + " (" + refs + " reference points)."
                    + (refs < 2 ? " Warning: this Altium version may need the reference points adjusted in the GUI." : "");
            });
        }

        /// <summary>
        /// Enables/disables teardrop generation flags on tracks/vias/pads (optionally one net).
        /// Altium's teardrop engine is version dependent; DRC/repour should follow.
        /// </summary>
        public static string PcbSetTeardrops(string net = null, bool enable = true)
        {
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            return WithPcbEdit(board, () =>
            {
                int changed = 0;
                var ids = new[] { PCB.TObjectId.eTrackObject, PCB.TObjectId.eViaObject, PCB.TObjectId.ePadObject };
                foreach (PCB.TObjectId id in ids)
                {
                    ForEachPcbObject(board, id, "PcbSetTeardrops", prim =>
                    {
                        if (!string.IsNullOrWhiteSpace(net)
                            && !string.Equals(NetNameOf(prim), net, StringComparison.OrdinalIgnoreCase)) return true;
                        try { prim.SetState_TearDrop(enable); changed++; } catch (Exception ex) { Catch.Log(ex); }
                        return true;
                    });
                }
                try { board.ViewManager_FullUpdate(); } catch (Exception ex) { Catch.Log(ex); }
                return (enable ? "Enabled" : "Disabled") + " teardrops on " + changed + " primitive(s).";
            });
        }

        // ------------------------------------------------------------------ selection / deletion

        /// <summary>
        /// Selects PCB primitives by type/net/layer (substring, case-insensitive).
        /// type: comma list of track,via,pad,arc,fill,poly,region,text (empty = all electrical).
        /// include_components=true also selects matching components (by designator/comment).
        /// </summary>
        public static string PcbSelectPrimitives(string type = null, string net = null, string layer = null,
            bool select = true, bool include_components = false)
        {
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            List<PCB.TObjectId> ids = ResolvePrimitiveTypes(type);
            if (ids == null) return "Error: unknown primitive type in '" + type + "'.";
            if (include_components) ids.Add(PCB.TObjectId.eComponentObject);

            return WithPcbEdit(board, () =>
            {
                int changed = 0;
                foreach (PCB.TObjectId id in ids)
                {
                    ForEachPcbObject(board, id, "PcbSelectPrimitives", prim =>
                    {
                        if (!MatchesPcbFilter(prim, net, layer)) return true;
                        try { prim.SetState_Selected(select); changed++; } catch (Exception ex) { Catch.Log(ex); }
                        return true;
                    });
                }
                try { board.ViewManager_FullUpdate(); } catch (Exception ex) { Catch.Log(ex); }
                return (select ? "Selected " : "Deselected ") + changed + " primitive(s).";
            });
        }

        private static bool MatchesPcbFilter(IPCB_Primitive prim, string net, string layer)
        {
            if (!string.IsNullOrWhiteSpace(net))
            {
                string n = NetNameOf(prim);
                if (n == null || n.IndexOf(net, StringComparison.OrdinalIgnoreCase) < 0) return false;
            }
            if (!string.IsNullOrWhiteSpace(layer))
            {
                string l = LayerNameOf(prim);
                if (l == null || l.IndexOf(layer, StringComparison.OrdinalIgnoreCase) < 0) return false;
            }
            return true;
        }

        private static List<PCB.TObjectId> ResolvePrimitiveTypes(string type)
        {
            var ids = new List<PCB.TObjectId>();
            if (string.IsNullOrWhiteSpace(type))
            {
                ids.AddRange(new[]
                {
                    PCB.TObjectId.eTrackObject, PCB.TObjectId.eViaObject, PCB.TObjectId.ePadObject,
                    PCB.TObjectId.eArcObject, PCB.TObjectId.eFillObject, PCB.TObjectId.ePolyObject,
                    PCB.TObjectId.eRegionObject, PCB.TObjectId.eTextObject
                });
                return ids;
            }
            foreach (string part in type.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!PcbObjectTypes.TryGetValue(part.Trim(), out PCB.TObjectId id)) return null;
                if (!ids.Contains(id)) ids.Add(id);
            }
            return ids;
        }

        /// <summary>
        /// Deletes every currently selected PCB object (use pcb_select_primitives first).
        /// Selected components are removed together with their primitives.
        /// </summary>
        public static string PcbDeleteSelected()
        {
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            return WithPcbEdit(board, () =>
            {
                var victims = new List<IPCB_Primitive>();
                var components = new List<IPCB_Component>();
                var ids = new[]
                {
                    PCB.TObjectId.eTrackObject, PCB.TObjectId.eViaObject, PCB.TObjectId.eArcObject,
                    PCB.TObjectId.eFillObject, PCB.TObjectId.ePolyObject, PCB.TObjectId.eRegionObject,
                    PCB.TObjectId.eTextObject, PCB.TObjectId.ePadObject, PCB.TObjectId.eComponentObject
                };
                foreach (PCB.TObjectId id in ids)
                {
                    ForEachPcbObject(board, id, "PcbDeleteSelected", prim =>
                    {
                        if (!SafeBool(() => prim.GetState_Selected())) return true;
                        var comp = prim as IPCB_Component;
                        if (comp != null) components.Add(comp); else victims.Add(prim);
                        return true;
                    });
                }
                int removed = 0;
                foreach (IPCB_Component comp in components) removed += RemovePcbComponent(board, comp);
                foreach (IPCB_Primitive prim in victims)
                {
                    try { board.RemovePCBObject(prim); removed++; } catch (Exception ex) { Catch.Log(ex); }
                }
                try { board.ViewManager_FullUpdate(); } catch (Exception ex) { Catch.Log(ex); }
                return removed == 0 ? "Nothing selected; nothing deleted." : "Deleted " + removed + " selected object(s).";
            });
        }

        /// <summary>Moves every selected PCB object by (dx, dy) mm.</summary>
        public static string PcbMoveSelected(double dx_mm, double dy_mm)
        {
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            return WithPcbEdit(board, () =>
            {
                int moved = 0;
                var ids = new[]
                {
                    PCB.TObjectId.eTrackObject, PCB.TObjectId.eViaObject, PCB.TObjectId.eArcObject,
                    PCB.TObjectId.eFillObject, PCB.TObjectId.ePolyObject, PCB.TObjectId.eRegionObject,
                    PCB.TObjectId.eTextObject, PCB.TObjectId.ePadObject, PCB.TObjectId.eComponentObject
                };
                foreach (PCB.TObjectId id in ids)
                {
                    ForEachPcbObject(board, id, "PcbMoveSelected", prim =>
                    {
                        if (!SafeBool(() => prim.GetState_Selected())) return true;
                        try { ModifyPcbPrimitive(prim, () => prim.MoveByXY(MMsToCoord(dx_mm), MMsToCoord(dy_mm))); moved++; } catch (Exception ex) { Catch.Log(ex); }
                        return true;
                    });
                }
                try { board.ViewManager_FullUpdate(); } catch (Exception ex) { Catch.Log(ex); }
                return moved == 0 ? "Nothing selected; nothing moved." : "Moved " + moved + " selected object(s).";
            });
        }

        /// <summary>Deletes a PCB component and all of its primitives (pads/text/etc.).</summary>
        public static string PcbDeleteComponent(string designator)
        {
            if (string.IsNullOrWhiteSpace(designator)) return "Error: designator is required.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            IPCB_Component comp = FindPcbComponent(board, designator);
            if (comp == null) return "Error: component '" + designator + "' not found on the PCB.";

            return WithPcbEdit(board, () =>
            {
                int removed = RemovePcbComponent(board, comp);
                try { board.ViewManager_FullUpdate(); } catch (Exception ex) { Catch.Log(ex); }
                return "Deleted component " + designator + " (" + removed + " object(s)).";
            });
        }

        private static int RemovePcbComponent(IPCB_Board board, IPCB_Component comp)
        {
            var children = new List<IPCB_Primitive>();
            object itObj = null;
            try
            {
                itObj = comp.Internal_GroupIterator_Create();
                var it = itObj as IPCB_AbstractIterator;
                if (it != null)
                {
                    object o = it.Internal_FirstPCBObject();
                    while (o != null)
                    {
                        var prim = o as IPCB_Primitive;
                        if (prim != null) children.Add(prim);
                        o = it.Internal_NextPCBObject();
                    }
                }
            }
            catch (Exception ex) { LogCatch("RemovePcbComponent.Iterate", ex); }
            finally
            {
                if (itObj != null)
                {
                    try { comp.GroupIterator_Destroy(ref itObj); } catch (Exception ex) { Catch.Log(ex); }
                }
            }
            int n = 0;
            foreach (IPCB_Primitive prim in children)
            {
                try { board.RemovePCBObject(prim); n++; } catch (Exception ex) { Catch.Log(ex); }
            }
            try { board.RemovePCBObject(comp); n++; } catch (Exception ex) { Catch.Log(ex); }
            return n;
        }

        // ------------------------------------------------------------------ pads / nets (surgical edits)

        /// <summary>
        /// Edits an existing pad: designator (empty = free pad search by name), padName,
        /// new sizes/hole/shape/rotation/layer (0 or empty = keep). shape rect|round|octagon.
        /// Example: {"designator": "U1", "padName": "1", "size_x_mm": 0.6, "size_y_mm": 1.2}.
        /// </summary>
        public static string PcbSetPad(string designator, string padName, double size_x_mm = 0,
            double size_y_mm = 0, double hole_mm = -1, string shape = null, double rotation = -1, string layer = null)
        {
            if (string.IsNullOrWhiteSpace(padName)) return "Error: padName is required.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            IPCB_Pad target = null;
            ForEachPcbObject(board, PCB.TObjectId.ePadObject, "PcbSetPad", prim =>
            {
                var pad = prim as IPCB_Pad;
                if (pad == null) return true;
                if (!string.Equals(SafeStr(() => pad.GetState_Name()), padName, StringComparison.OrdinalIgnoreCase)) return true;
                if (!string.IsNullOrWhiteSpace(designator))
                {
                    string ownerDesignator = null;
                    try
                    {
                        var owner = IPCB_PrimitiveHelper.GetState_Component(pad) as IPCB_Component;
                        if (owner != null)
                        {
                            IPCB_Text nameText = IPCB_ComponentHelper.GetState_Name(owner);
                            ownerDesignator = nameText == null ? null : SafeStr(() => nameText.GetState_Text());
                        }
                    }
                    catch (Exception ex) { Catch.Log(ex); }
                    if (!string.Equals(ownerDesignator, designator, StringComparison.OrdinalIgnoreCase)) return true;
                }
                target = pad;
                return false;
            });
            if (target == null) return "Error: pad '" + padName + "'" + (string.IsNullOrWhiteSpace(designator) ? "" : " of " + designator) + " not found.";

            return WithPcbEdit(board, () =>
            {
                ModifyPcbPrimitive(target, () =>
                {
                if (size_x_mm > 0) { target.SetState_TopXSize(MMsToCoord(size_x_mm)); target.SetState_MidXSize(MMsToCoord(size_x_mm)); target.SetState_BotXSize(MMsToCoord(size_x_mm)); }
                if (size_y_mm > 0) { target.SetState_TopYSize(MMsToCoord(size_y_mm)); target.SetState_MidYSize(MMsToCoord(size_y_mm)); target.SetState_BotYSize(MMsToCoord(size_y_mm)); }
                if (hole_mm >= 0) target.SetState_HoleSize(MMsToCoord(hole_mm));
                if (!string.IsNullOrWhiteSpace(shape))
                {
                    int sh = PadShapeOf(shape);
                    target.SetState_TopShape(sh); target.SetState_MidShape(sh); target.SetState_BotShape(sh);
                }
                if (rotation >= 0) { try { target.SetState_Rotation(rotation); } catch (Exception ex) { Catch.Log(ex); } }
                if (!string.IsNullOrWhiteSpace(layer)) target.SetState_Layer(LayerFromName(layer));
                });
                try { board.ViewManager_FullUpdate(); } catch (Exception ex) { Catch.Log(ex); }
                return "Updated pad '" + padName + "'" + (string.IsNullOrWhiteSpace(designator) ? "" : " of " + designator) + ".";
            });
        }

        /// <summary>Renames a PCB net (all primitives follow the net object).</summary>
        public static string PcbRenameNet(string oldName, string newName)
        {
            if (string.IsNullOrWhiteSpace(oldName) || string.IsNullOrWhiteSpace(newName))
                return "Error: oldName and newName are required.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            IPCB_Net net = FindNet(board, oldName);
            if (net == null) return "Error: net '" + oldName + "' not found.";
            if (FindNet(board, newName) != null) return "Error: net '" + newName + "' already exists.";
            return WithPcbEdit(board, () =>
            {
                net.SetState_Name(newName);
                return "Renamed net '" + oldName + "' -> '" + newName + "'.";
            });
        }

        // ------------------------------------------------------------------ placement from library

        /// <summary>
        /// Places a footprint from a .PcbLib/.IntLib directly on the board (without a
        /// schematic import). footprintName = footprint pattern, libraryPath = full library
        /// path. designator/comment/rotation/layer are applied after placement.
        /// Experimental: verify the result with pcb_get_component_info.
        /// </summary>
        public static string PcbPlaceComponent(string footprintName, string libraryPath, double x_mm, double y_mm,
            string designator = null, double rotation = 0, string layer = "top", string comment = null)
        {
            if (string.IsNullOrWhiteSpace(footprintName)) return "Error: footprintName is required.";
            if (string.IsNullOrWhiteSpace(libraryPath)) return "Error: libraryPath is required.";
            if (!System.IO.File.Exists(libraryPath)) return "Error: library not found: " + libraryPath;
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            return WithPcbEdit(board, () =>
            {
                object srv = GetPcbServerObject();
                object loaded = ((IPCB_ServerInterface)srv).Internal_LoadCompFromLibrary(footprintName, libraryPath);
                if (loaded == null) return "Error: footprint '" + footprintName + "' not found in " + libraryPath + ".";
                var libComp = loaded as IPCB_LibComponent;
                if (libComp == null) return "Error: '" + footprintName + "' is not a PCB footprint (loaded " + loaded.GetType().Name + ").";

                var comp = (IPCB_Component)PcbCreate(PCB.TObjectId.eComponentObject);
                comp.SetState_Pattern(footprintName);
                try { comp.SetState_SourceFootprintLibrary(libraryPath); } catch (Exception ex) { Catch.Log(ex); }
                try { comp.SetState_SourceLibReference(footprintName); } catch (Exception ex) { Catch.Log(ex); }
                try { comp.SetState_Height(SafeInt(() => libComp.GetState_Height())); } catch (Exception ex) { Catch.Log(ex); }
                comp.SetState_XLocation(MMsToCoord(x_mm));
                comp.SetState_YLocation(MMsToCoord(y_mm));
                board.AddPCBObject(comp);

                int cloned = CloneGroupChildren(libComp, comp, board, MMsToCoord(x_mm), MMsToCoord(y_mm));
                if (cloned == 0)
                {
                    try { board.RemovePCBObject(comp); } catch (Exception ex) { Catch.Log(ex); }
                    return "Error: footprint '" + footprintName + "' loaded but no primitives were copied. "
                        + "This Altium version may not expose library component cloning - use pcb_update_from_schematic instead.";
                }

                if (!string.IsNullOrWhiteSpace(designator))
                {
                    try { comp.SetState_SourceDesignator(designator); } catch (Exception ex) { Catch.Log(ex); }
                    var nameText = IPCB_ComponentHelper.GetState_Name(comp);
                    if (nameText != null) nameText.SetState_Text(designator);
                }
                if (!string.IsNullOrWhiteSpace(comment))
                {
                    var commentText = IPCB_ComponentHelper.GetState_Comment(comp);
                    if (commentText != null) commentText.SetState_Text(comment);
                }

                if (!string.IsNullOrWhiteSpace(layer) && IsBottomSide(layer))
                {
                    try { comp.FlipComponent(); } catch (Exception ex) { LogCatch("PcbPlaceComponent.Flip", ex); }
                }
                if (Math.Abs(rotation) > 0.001)
                {
                    try { comp.RotateAroundXY(comp.GetState_XLocation(), comp.GetState_YLocation(), rotation); }
                    catch (Exception ex) { LogCatch("PcbPlaceComponent.Rotate", ex); }
                }
                try { comp.Rebuild(); } catch (Exception ex) { Catch.Log(ex); }
                try { board.ViewManager_GraphicallyInvalidatePrimitive(comp); } catch (Exception ex) { Catch.Log(ex); }

                return "Placed '" + footprintName + "' at (" + x_mm + ", " + y_mm + ") mm with " + cloned
                    + " primitive(s)" + (string.IsNullOrWhiteSpace(designator) ? "" : " as " + designator) + ".";
            });
        }

        private static int CloneGroupChildren(IPCB_Group source, IPCB_Component target, IPCB_Board board, int dx, int dy)
        {
            int cloned = 0;
            object itObj = null;
            try
            {
                itObj = source.Internal_GroupIterator_Create();
                var it = itObj as IPCB_AbstractIterator;
                if (it == null) return 0;
                object o = it.Internal_FirstPCBObject();
                while (o != null)
                {
                    var prim = o as IPCB_Primitive;
                    if (prim != null)
                    {
                        var clone = prim.Internal_Replicate() as IPCB_Primitive;
                        if (clone != null)
                        {
                            try { clone.SetState_Component(target); } catch (Exception ex) { Catch.Log(ex); }
                            try { clone.MoveByXY(dx, dy); } catch (Exception ex) { Catch.Log(ex); }
                            try { clone.SetState_Board(board); } catch (Exception ex) { Catch.Log(ex); }
                            try { board.AddPCBObject(clone); cloned++; } catch (Exception ex) { Catch.Log(ex); }
                        }
                    }
                    o = it.Internal_NextPCBObject();
                }
            }
            catch (Exception ex) { LogCatch("CloneGroupChildren", ex); }
            finally
            {
                if (itObj != null)
                {
                    try { source.GroupIterator_Destroy(ref itObj); } catch (Exception ex) { Catch.Log(ex); }
                }
            }
            return cloned;
        }
    }
}
