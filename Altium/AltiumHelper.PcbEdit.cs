extern alias SDKInterfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using PCB;

namespace AI.Assistant
{
    /// <summary>
    /// PCB editing tools: component placement, tracks, vias, polygons, deletions.
    /// Single-call tools and EcoEngine batch ops (pcb_apply_eco). All coordinates mm.
    /// Mutations are wrapped in PreProcess/PostProcess + undo brackets and repaint.
    /// </summary>
    public static partial class AltiumHelper
    {
        // ------------------------------------------------------------------ ECO op registration

        /// <summary>Registers PCB ECO ops with the <see cref="EcoEngine"/>.</summary>
        internal static void RegisterPcbEditOps()
        {
            EcoEngine.RegisterOp("pcb_move_component", a => DesignJson.Bool(a, "__dry")
                ? "Would move '" + DesignJson.Str(a, "designator") + "' to (" + DesignJson.Num(a, "x_mm") + ", " + DesignJson.Num(a, "y_mm") + ") mm."
                : PcbMoveComponent(DesignJson.Str(a, "designator"), DesignJson.Num(a, "x_mm"), DesignJson.Num(a, "y_mm")));
            EcoEngine.RegisterOp("pcb_rotate_component", a => DesignJson.Bool(a, "__dry")
                ? "Would rotate '" + DesignJson.Str(a, "designator") + "' by " + DesignJson.Num(a, "degrees", 90) + " degrees."
                : PcbRotateComponent(DesignJson.Str(a, "designator"), DesignJson.Num(a, "degrees", 90)));
            EcoEngine.RegisterOp("pcb_flip_component", a => DesignJson.Bool(a, "__dry")
                ? "Would flip '" + DesignJson.Str(a, "designator") + "' to the opposite side."
                : PcbFlipComponent(DesignJson.Str(a, "designator")));
            EcoEngine.RegisterOpResult("pcb_add_track", a => PcbAddTrackCore(a));
            EcoEngine.RegisterOpResult("pcb_add_via", a => PcbAddViaCore(a));
            EcoEngine.RegisterOpResult("pcb_add_polygon", a => PcbAddPolygonCore(a));
            EcoEngine.RegisterOp("pcb_delete_net_primitives", a => DesignJson.Bool(a, "__dry")
                ? "Would delete " + (string.IsNullOrEmpty(DesignJson.Str(a, "type")) ? "any" : DesignJson.Str(a, "type")) +
                    " primitives" + (string.IsNullOrEmpty(DesignJson.Str(a, "net")) ? "" : " on net '" + DesignJson.Str(a, "net") + "'") +
                    (string.IsNullOrEmpty(DesignJson.Str(a, "layer")) ? "" : " on layer '" + DesignJson.Str(a, "layer") + "'") + "."
                : PcbDeletePrimitives(DesignJson.Str(a, "type"), DesignJson.Str(a, "net"), DesignJson.Str(a, "layer")));
            EcoEngine.RegisterOp("pcb_set_board_outline", a => DesignJson.Bool(a, "__dry")
                ? "Would set board outline" + (string.IsNullOrEmpty(DesignJson.Str(a, "points")) ? " " + DesignJson.Num(a, "width_mm") + " x " + DesignJson.Num(a, "height_mm") + " mm" : " (polygon)") + "."
                : PcbSetBoardOutline(DesignJson.Num(a, "width_mm"), DesignJson.Num(a, "height_mm"), DesignJson.Num(a, "center_x_mm"), DesignJson.Num(a, "center_y_mm"), DesignJson.Str(a, "points")));
            EcoEngine.RegisterOp("pcb_create_net", a => DesignJson.Bool(a, "__dry")
                ? "Would create net '" + DesignJson.Str(a, "net_name") + "'."
                : PcbCreateNet(DesignJson.Str(a, "net_name")));
            EcoEngine.RegisterOp("pcb_add_text", a => DesignJson.Bool(a, "__dry")
                ? "Would add text '" + DesignJson.Str(a, "text") + "' at (" + DesignJson.Num(a, "x_mm") + ", " + DesignJson.Num(a, "y_mm") + ") mm."
                : PcbAddText(DesignJson.Str(a, "text"), DesignJson.Num(a, "x_mm"), DesignJson.Num(a, "y_mm"), DesignJson.Num(a, "height_mm", 1.5), DesignJson.Str(a, "layer", "Top Overlay"), DesignJson.Num(a, "rotation")));
            EcoEngine.RegisterOp("sch_annotate", a => DesignJson.Bool(a, "__dry")
                ? "Would annotate schematic components" + (string.IsNullOrEmpty(DesignJson.Str(a, "prefix")) ? "" : " (prefix '" + DesignJson.Str(a, "prefix") + "')") + "."
                : SchAnnotate(DesignJson.Str(a, "prefix"), DesignJson.Bool(a, "reset")));

            // Extended primitives / objects.
            EcoEngine.RegisterOp("pcb_add_arc", a => Dry(a, "Would add an arc.") ??
                PcbAddArc(DesignJson.Str(a, "layer", "Top"), DesignJson.Num(a, "cx_mm"), DesignJson.Num(a, "cy_mm"),
                    DesignJson.Num(a, "radius_mm"), DesignJson.Num(a, "start_deg"), DesignJson.Num(a, "end_deg", 360),
                    DesignJson.Num(a, "width_mm", 0.2), DesignJson.Str(a, "net")));
            EcoEngine.RegisterOp("pcb_add_fill", a => Dry(a, "Would add a fill.") ??
                PcbAddFill(DesignJson.Str(a, "layer", "Top"), DesignJson.Num(a, "x1_mm"), DesignJson.Num(a, "y1_mm"),
                    DesignJson.Num(a, "x2_mm"), DesignJson.Num(a, "y2_mm"), DesignJson.Str(a, "net"), DesignJson.Num(a, "rotation")));
            EcoEngine.RegisterOp("pcb_add_region", a => Dry(a, "Would add a region.") ??
                PcbAddRegion(DesignJson.Str(a, "layer", "Top"), DesignJson.Str(a, "points"), DesignJson.Str(a, "net"),
                    DesignJson.Str(a, "holes"), DesignJson.Bool(a, "cutout")));
            EcoEngine.RegisterOp("pcb_add_keepout", a => Dry(a, "Would add a keepout.") ??
                PcbAddKeepout(DesignJson.Str(a, "layer", "Keep-Out Layer"), DesignJson.Str(a, "points"), DesignJson.Str(a, "net")));
            EcoEngine.RegisterOp("pcb_add_pad", a => Dry(a, "Would add a pad.") ??
                PcbAddPad(DesignJson.Str(a, "name"), DesignJson.Num(a, "x_mm"), DesignJson.Num(a, "y_mm"),
                    DesignJson.Num(a, "size_x_mm", 1), DesignJson.Num(a, "size_y_mm", 1),
                    DesignJson.Num(a, "hole_mm"), DesignJson.Str(a, "shape", "rect"), DesignJson.Str(a, "net"),
                    DesignJson.Num(a, "rotation"), DesignJson.Str(a, "layer", "top")));
            EcoEngine.RegisterOp("pcb_add_dimension", a => Dry(a, "Would add a dimension.") ??
                PcbAddDimension(DesignJson.Str(a, "layer", "Mechanical 1"), DesignJson.Num(a, "x1_mm"), DesignJson.Num(a, "y1_mm"),
                    DesignJson.Num(a, "x2_mm"), DesignJson.Num(a, "y2_mm"), DesignJson.Str(a, "text")));
            EcoEngine.RegisterOp("pcb_set_pad", a => Dry(a, "Would update pad '" + DesignJson.Str(a, "padName") + "'.") ??
                PcbSetPad(DesignJson.Str(a, "designator"), DesignJson.Str(a, "padName"), DesignJson.Num(a, "size_x_mm"),
                    DesignJson.Num(a, "size_y_mm"), DesignJson.Num(a, "hole_mm", -1), DesignJson.Str(a, "shape"),
                    DesignJson.Num(a, "rotation", -1), DesignJson.Str(a, "layer")));
            EcoEngine.RegisterOp("pcb_rename_net", a => Dry(a, "Would rename net.") ??
                PcbRenameNet(DesignJson.Str(a, "oldName"), DesignJson.Str(a, "newName")));
            EcoEngine.RegisterOp("pcb_add_teardrops", a => Dry(a, "Would set teardrops.") ??
                PcbSetTeardrops(DesignJson.Str(a, "net"), DesignJson.Bool(a, "enable", true)));
            EcoEngine.RegisterOp("pcb_delete_component", a => Dry(a, "Would delete component '" + DesignJson.Str(a, "designator") + "'.") ??
                PcbDeleteComponent(DesignJson.Str(a, "designator")));
            EcoEngine.RegisterOp("pcb_select_primitives", a => Dry(a, "Would change the selection.") ??
                PcbSelectPrimitives(DesignJson.Str(a, "type"), DesignJson.Str(a, "net"), DesignJson.Str(a, "layer"),
                    DesignJson.Bool(a, "select", true), DesignJson.Bool(a, "include_components")));
            EcoEngine.RegisterOp("pcb_delete_selected", a => Dry(a, "Would delete the selected objects.") ??
                PcbDeleteSelected());
            EcoEngine.RegisterOp("pcb_move_selected", a => Dry(a, "Would move the selected objects.") ??
                PcbMoveSelected(DesignJson.Num(a, "dx_mm"), DesignJson.Num(a, "dy_mm")));
            EcoEngine.RegisterOp("pcb_create_diff_pair", a => Dry(a, "Would create differential pair '" + DesignJson.Str(a, "pairName") + "'.") ??
                PcbCreateDiffPair(DesignJson.Str(a, "pairName"), DesignJson.Str(a, "posNet"), DesignJson.Str(a, "negNet")));
            EcoEngine.RegisterOp("pcb_create_component_class", a => Dry(a, "Would create/extend component class.") ??
                PcbCreateComponentClass(DesignJson.Str(a, "className"), DesignJson.Str(a, "designators")));
            EcoEngine.RegisterOp("pcb_create_net_class", a => Dry(a, "Would create/extend net class.") ??
                PcbCreateNetClass(DesignJson.Str(a, "className"), DesignJson.Str(a, "netNames")));
            EcoEngine.RegisterOp("pcb_rule_create", a => Dry(a, "Would create rule '" + DesignJson.Str(a, "name") + "'.") ??
                PcbRuleCreate(DesignJson.Str(a, "kind"), DesignJson.Str(a, "name"), DesignJson.Str(a, "scope1", "All"),
                    DesignJson.Str(a, "scope2"), DesignJson.Str(a, "propsJson")));
        }

        /// <summary>Runs <paramref name="edit"/> inside PCB edit brackets (undo + repaint).</summary>
        private static string WithPcbEdit(IPCB_Board board, Func<string> edit)
        {
            if (board == null) return "Error: no PCB board open.";
            if (EcoEngine.IsInsideBatch)
            {
                // The EcoEngine already opened Pre/PostProcess + undo brackets around the
                // whole batch; nesting another pair here would end the batch's undo
                // transaction prematurely. Just run the edit body.
                try { return edit(); }
                catch (Exception ex) { return "Error: " + ex.Message; }
            }
            object srv = GetPcbServerObject();
            try { ((IPCB_ServerInterface)srv)?.PreProcess(); } catch (Exception ex) { Catch.Log(ex); }
            try { board.NewUndo(); } catch (Exception ex) { Catch.Log(ex); }
            string result;
            try { result = edit(); }
            catch (Exception ex) { result = "Error: " + ex.Message; }
            try { board.EndUndo(); } catch (Exception ex) { Catch.Log(ex); }
            try { ((IPCB_ServerInterface)srv)?.PostProcess(); } catch (Exception ex) { Catch.Log(ex); }
            try { board.ViewManager_FullUpdate(); } catch (Exception ex) { Catch.Log(ex); }
            try { board.Update_PCBGraphicalView(false, true); } catch (Exception ex) { Catch.Log(ex); }
            return result;
        }

        private static object PcbCreate(PCB.TObjectId id)
        {
            object srv = GetPcbServerObject();
            if (srv == null) throw new InvalidOperationException("PCB server is not running.");
            object o = ((IPCB_ServerInterface)srv).Internal_PCBObjectFactory((int)id, 0, 0);
            if (o == null) throw new InvalidOperationException("PCBObjectFactory returned null for " + id);
            return o;
        }

        // Notify the board of changes to an existing primitive, including undo and connectivity.
        private static void ModifyPcbPrimitive(IPCB_Primitive primitive, Action edit)
        {
            primitive.BeginModify();
            try { edit(); }
            finally { primitive.EndModify(); }
        }

        internal static IPCB_Net FindNet(IPCB_Board board, string netName)
        {
            if (string.IsNullOrWhiteSpace(netName)) return null;
            IPCB_Net found = null;
            ForEachPcbObject(board, PCB.TObjectId.eNetObject, "FindNet", prim =>
            {
                var net = prim as IPCB_Net;
                if (net != null && string.Equals(SafeStr(() => net.GetState_Name()), netName, StringComparison.OrdinalIgnoreCase))
                {
                    found = net;
                    return false;
                }
                return true;
            });
            return found;
        }

        internal static int LayerFromName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return (int)TV6_Layer.eV6_TopLayer;
            string n = name.Trim().Replace(" ", "").Replace("-", "");
            foreach (TV6_Layer l in Enum.GetValues(typeof(TV6_Layer)))
            {
                string short1 = LayerShortName(l);
                if (string.Equals(short1, n, StringComparison.OrdinalIgnoreCase)) return (int)l;
                if (string.Equals(short1.Replace("Layer", ""), n, StringComparison.OrdinalIgnoreCase)) return (int)l;
            }
            if (n.Equals("top", StringComparison.OrdinalIgnoreCase)) return (int)TV6_Layer.eV6_TopLayer;
            if (n.Equals("bottom", StringComparison.OrdinalIgnoreCase) || n.Equals("bot", StringComparison.OrdinalIgnoreCase)) return (int)TV6_Layer.eV6_BottomLayer;
            if (n.Equals("keepout", StringComparison.OrdinalIgnoreCase)) return (int)TV6_Layer.eV6_KeepOutLayer;
            if (n.Equals("multilayer", StringComparison.OrdinalIgnoreCase)) return (int)TV6_Layer.eV6_MultiLayer;
            return (int)TV6_Layer.eV6_TopLayer;
        }

        // ------------------------------------------------------------------ component ops

        /// <summary>Moves a PCB component to a new position (mm).</summary>
        public static string PcbMoveComponent(string designator, double x_mm, double y_mm)
        {
            if (string.IsNullOrWhiteSpace(designator)) return "Error: designator is required.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            IPCB_Component comp = FindPcbComponent(board, designator);
            if (comp == null) return "Error: component '" + designator + "' not found on the PCB.";
            return WithPcbEdit(board, () =>
            {
                ModifyPcbPrimitive(comp, () => comp.MoveToXY(MMsToCoord(x_mm), MMsToCoord(y_mm)));
                try { comp.Rebuild(); } catch (Exception ex) { Catch.Log(ex); }
                try { board.ViewManager_GraphicallyInvalidatePrimitive(comp); } catch (Exception ex) { Catch.Log(ex); }
                return "Moved " + designator + " to (" + x_mm + ", " + y_mm + ") mm.";
            });
        }

        /// <summary>Rotates a PCB component by the given angle in degrees (default 90).</summary>
        public static string PcbRotateComponent(string designator, double degrees = 90)
        {
            if (string.IsNullOrWhiteSpace(designator)) return "Error: designator is required.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            IPCB_Component comp = FindPcbComponent(board, designator);
            if (comp == null) return "Error: component '" + designator + "' not found on the PCB.";
            return WithPcbEdit(board, () =>
            {
                try { ModifyPcbPrimitive(comp, () => comp.RotateAroundXY(comp.GetState_XLocation(), comp.GetState_YLocation(), degrees)); }
                catch (Exception ex) { return "Error: rotation failed: " + ex.Message; }
                try { comp.Rebuild(); } catch (Exception ex) { Catch.Log(ex); }
                try { board.ViewManager_GraphicallyInvalidatePrimitive(comp); } catch (Exception ex) { Catch.Log(ex); }
                return "Rotated " + designator + " by " + degrees + " degrees.";
            });
        }

        /// <summary>Flips a PCB component to the opposite board side.</summary>
        public static string PcbFlipComponent(string designator)
        {
            if (string.IsNullOrWhiteSpace(designator)) return "Error: designator is required.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            IPCB_Component comp = FindPcbComponent(board, designator);
            if (comp == null) return "Error: component '" + designator + "' not found on the PCB.";
            return WithPcbEdit(board, () =>
            {
                try { ModifyPcbPrimitive(comp, () => comp.FlipComponent()); }
                catch (Exception ex) { return "Error: flip failed: " + ex.Message; }
                try { comp.Rebuild(); } catch (Exception ex) { Catch.Log(ex); }
                try { board.ViewManager_GraphicallyInvalidatePrimitive(comp); } catch (Exception ex) { Catch.Log(ex); }
                return "Flipped " + designator + " to the opposite side.";
            });
        }

        // ------------------------------------------------------------------ track / via / polygon

        /// <summary>
        /// Adds a single-track segment. layer: Top|Bottom|MidLayer1..16|InternalPlane1..16|
        /// any layer name. width_mm: track width. net: optional net name to assign.
        /// </summary>
        public static string PcbAddTrack(string layer, double x1_mm, double y1_mm, double x2_mm, double y2_mm, double width_mm, string net = null)
        {
            var a = new Dictionary<string, object>
            {
                ["layer"] = layer,
                ["width_mm"] = width_mm,
                ["net"] = net,
                ["points"] = new List<object>
                {
                    new List<object> { x1_mm, y1_mm },
                    new List<object> { x2_mm, y2_mm }
                }
            };
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            return WithPcbEdit(board, () => PcbAddTrackCore(a).ToString());
        }

        private static ToolResult PcbAddTrackCore(Dictionary<string, object> a)
        {
            string layer = DesignJson.Str(a, "layer", "Top");
            double width = DesignJson.Num(a, "width_mm", 0.254);
            string netName = DesignJson.Str(a, "net");
            List<double[]> pts = ParsePoints(a);
            if (pts == null || pts.Count < 2) return ToolResult.Failure("track needs at least 2 points (mm).");
            if (double.IsNaN(width) || double.IsInfinity(width) || width <= 0)
                return ToolResult.Failure("track width must be finite and positive.");
            if (!TryResolveLayer(layer, out TV6_Layer trackLayer))
                return ToolResult.Failure("unknown track layer '" + layer + "'.");
            if (IsDryEco(a)) return ToolResult.Success("Would add " + (pts.Count - 1) + " track segment(s) on " + layer + ", width " + width + " mm, net '" + (netName ?? "") + "'.");

            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return ToolResult.Failure(err);
            IPCB_Net net = FindNet(board, netName);
            if (!string.IsNullOrWhiteSpace(netName) && net == null)
                return ToolResult.Failure("net '" + netName + "' not found on the board.");

            int created = 0;
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                var track = (IPCB_Track)PcbCreate(PCB.TObjectId.eTrackObject);
                track.SetState_X1(MMsToCoord(pts[i][0]));
                track.SetState_Y1(MMsToCoord(pts[i][1]));
                track.SetState_X2(MMsToCoord(pts[i + 1][0]));
                track.SetState_Y2(MMsToCoord(pts[i + 1][1]));
                track.SetState_Width(MMsToCoord(width));
                track.SetState_Layer((int)trackLayer);
                if (net != null) track.SetState_Net(net);
                board.AddPCBObject(track);
                created++;
            }
            return ToolResult.Success("Added " + created + " track segment(s) on " + layer + (net != null ? " (net " + netName + ")" : "") + ".");
        }

        private static bool IsDryEco(Dictionary<string, object> a) { return DesignJson.Bool(a, "__dry"); }

        /// <summary>Adds a via. size_mm: pad diameter; hole_mm: drill diameter; net optional.</summary>
        public static string PcbAddVia(double x_mm, double y_mm, double size_mm = 0.8, double hole_mm = 0.4, string net = null,
            string from_layer = null, string to_layer = null)
        {
            var a = new Dictionary<string, object>
            {
                ["x_mm"] = x_mm,
                ["y_mm"] = y_mm,
                ["size_mm"] = size_mm,
                ["hole_mm"] = hole_mm,
                ["net"] = net,
                ["from_layer"] = from_layer,
                ["to_layer"] = to_layer
            };
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            return WithPcbEdit(board, () => PcbAddViaCore(a).ToString());
        }

        private static ToolResult PcbAddViaCore(Dictionary<string, object> a)
        {
            double x = DesignJson.Num(a, "x_mm"), y = DesignJson.Num(a, "y_mm");
            double size = DesignJson.Num(a, "size_mm", 0.8), hole = DesignJson.Num(a, "hole_mm", 0.4);
            string netName = DesignJson.Str(a, "net");
            string fromLayer = DesignJson.Str(a, "from_layer");
            string toLayer = DesignJson.Str(a, "to_layer");
            if (!TryPointCoordinate(x, out double validX) || !TryPointCoordinate(y, out double validY) ||
                double.IsNaN(size) || double.IsInfinity(size) || double.IsNaN(hole) || double.IsInfinity(hole) ||
                hole <= 0 || size <= hole)
                return ToolResult.Failure("via coordinates must be finite and size_mm must exceed a positive hole_mm.");
            if (IsDryEco(a)) return ToolResult.Success("Would add via at (" + x + ", " + y + ") mm, size " + size + "/" + hole + " mm, net '" + (netName ?? "") + "'.");

            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return ToolResult.Failure(err);
            IPCB_Net net = FindNet(board, netName);
            if (!string.IsNullOrWhiteSpace(netName) && net == null)
                return ToolResult.Failure("net '" + netName + "' not found on the board.");

            var via = (IPCB_Via)PcbCreate(PCB.TObjectId.eViaObject);
            via.SetState_XLocation(MMsToCoord(x));
            via.SetState_YLocation(MMsToCoord(y));
            via.SetState_Size(MMsToCoord(size));
            via.SetState_HoleSize(MMsToCoord(hole));
            TrySetViaLayers(via);
            if (!string.IsNullOrWhiteSpace(fromLayer) || !string.IsNullOrWhiteSpace(toLayer))
            {
                if (!TrySetViaLayer(via, board, fromLayer ?? "Top", true))
                    return ToolResult.Failure("unknown from_layer '" + fromLayer + "'.");
                if (!TrySetViaLayer(via, board, toLayer ?? "Bottom", false))
                    return ToolResult.Failure("unknown to_layer '" + toLayer + "'.");
            }
            if (net != null) via.SetState_Net(net);
            board.AddPCBObject(via);
            string span = string.IsNullOrWhiteSpace(fromLayer) && string.IsNullOrWhiteSpace(toLayer)
                ? ""
                : " (" + (fromLayer ?? "Top") + " -> " + (toLayer ?? "Bottom") + ")";
            return ToolResult.Success("Added via at (" + x + ", " + y + ") mm" + (net != null ? " (net " + netName + ")" : "") + span + ".");
        }

        /// <summary>Resolves a layer name to the SDK V7 layer object used by via/pad spans.</summary>
        private static IV7_Layer PcbV7Layer(IPCB_Board board, string layerName)
        {
            try
            {
                TV6_Layer resolved;
                if (!TryResolveLayer(layerName, out resolved)) return null;
                var stack = board.Internal_GetState_LayerStack() as IPCB_LayerStack;
                if (stack == null) return null;
                IPCB_LayerObject layer = stack.LayerObject(resolved);
                return layer == null ? null : layer.Internal_V7_LayerID();
            }
            catch (Exception ex) { LogCatch("PcbV7Layer", ex); return null; }
        }

        private static bool TrySetViaLayer(IPCB_Via via, IPCB_Board board, string layerName, bool low)
        {
            IV7_Layer layer = PcbV7Layer(board, layerName);
            if (layer == null) return false;
            try
            {
                if (low) via.SetState_LowLayer(layer);
                else via.SetState_HighLayer(layer);
                return true;
            }
            catch (Exception ex) { LogCatch("TrySetViaLayer", ex); return false; }
        }

        private static void TrySetViaLayers(IPCB_Via via)
        {
            try
            {
                object srv = GetPcbServerObject();
                var utils = ((IPCB_ServerInterface)srv).Internal_LayerUtils() as IPCB_LayerUtils;
                if (utils == null) return;
                IV7_Layer top = utils.Internal_FromString("Top Layer");
                IV7_Layer bottom = utils.Internal_FromString("Bottom Layer");
                if (top != null) via.SetState_LowLayer(top);
                if (bottom != null) via.SetState_HighLayer(bottom);
            }
            catch (Exception ex) { LogCatch("TrySetViaLayers", ex); }
        }

        /// <summary>
        /// Adds a polygon pour. points: JSON array of [x,y] mm pairs (at least 3).
        /// layer: signal layer name. net: net to connect (usually GND). Repours automatically.
        /// </summary>
        public static string PcbAddPolygon(string net, string layer, string points)
        {
            var a = new Dictionary<string, object> { ["net"] = net, ["layer"] = layer, ["points"] = points };
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            return WithPcbEdit(board, () => PcbAddPolygonCore(a).ToString());
        }

        private static ToolResult PcbAddPolygonCore(Dictionary<string, object> a)
        {
            string netName = DesignJson.Str(a, "net");
            string layer = DesignJson.Str(a, "layer", "Top");
            List<double[]> pts = ParsePoints(a);
            if (pts == null || pts.Count < 3) return ToolResult.Failure("polygon needs at least 3 points (mm).");
            if (!TryResolveLayer(layer, out TV6_Layer polygonLayer)) return ToolResult.Failure("unknown polygon layer '" + layer + "'.");
            if (IsDryEco(a)) return ToolResult.Success("Would add polygon on " + layer + " with " + pts.Count + " vertices, net '" + (netName ?? "") + "'.");

            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return ToolResult.Failure(err);
            IPCB_Net net = FindNet(board, netName);
            if (!string.IsNullOrWhiteSpace(netName) && net == null)
                return ToolResult.Failure("net '" + netName + "' not found on the board.");

            var poly = (IPCB_Polygon)PcbCreate(PCB.TObjectId.ePolyObject);
            poly.SetState_PointCount(pts.Count);
            for (int i = 0; i < pts.Count; i++)
            {
                var seg = new PolySegment();
                seg.Data = new SPolySegment
                {
                    Kind = TPolySegmentType.ePolySegmentLine,
                    Vx = MMsToCoord(pts[i][0]),
                    Vy = MMsToCoord(pts[i][1])
                };
                IPCB_PolygonHelper.SetState_Segments(poly, i, seg);
            }
            poly.SetState_Layer((int)polygonLayer);
            if (net != null) poly.SetState_Net(net);
            try { poly.SetState_RemoveDead(true); } catch (Exception ex) { Catch.Log(ex); }
            try { poly.SetState_AvoidObsticles(true); } catch (Exception ex) { Catch.Log(ex); }
            try { IPCB_PolygonHelper.SetState_PolyHatchStyle(poly, TPolyHatchStyle.ePolySolid); } catch (Exception ex) { Catch.Log(ex); }
            board.AddPCBObject(poly);
            try { poly.Rebuild(); } catch (Exception ex) { LogCatch("PcbAddPolygon.Rebuild", ex); return ToolResult.Failure("Polygon was added, but rebuild failed: " + ex.Message + ". Inspect the partial change before retrying."); }
            return ToolResult.Success("Added polygon on " + layer + " with " + pts.Count + " vertices" + (net != null ? " (net " + netName + ")" : "") + ".");
        }

        /// <summary>Repours all polygon pours on the board (or only those on the given net).</summary>
        public static string PcbRepourPolygons(string net = null)
        {
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            return WithPcbEdit(board, () =>
            {
                int repoured = 0;
                int failed = 0;
                ForEachPcbObject(board, PCB.TObjectId.ePolyObject, "PcbRepourPolygons", prim =>
                {
                    var poly = prim as IPCB_Polygon;
                    if (poly == null) return true;
                    if (!string.IsNullOrWhiteSpace(net) && !string.Equals(NetNameOf(poly), net, StringComparison.OrdinalIgnoreCase)) return true;
                    try { poly.Rebuild(); poly.CopperPourValidate(); repoured++; }
                    catch (Exception ex) { failed++; Catch.Log(ex); }
                    return true;
                });
                return (failed > 0 ? "Error: partial repour; " : "") + "Repoured " + repoured + " polygon(s)" + (failed > 0 ? "; " + failed + " failed" : "") + ".";
            });
        }

        /// <summary>
        /// Deletes primitives matching ALL given filters. At least one of type/net/layer
        /// is required. type: track|via|pad|arc|fill|poly|text. Returns the deleted count.
        /// </summary>
        public static string PcbDeletePrimitives(string type = null, string net = null, string layer = null)
        {
            if (string.IsNullOrWhiteSpace(type) && string.IsNullOrWhiteSpace(net) && string.IsNullOrWhiteSpace(layer))
                return "Error: provide at least one filter (type, net or layer). Refusing to delete everything.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            var ids = new List<PCB.TObjectId>();
            if (!string.IsNullOrWhiteSpace(type))
            {
                foreach (string part in type.Split(',', ' '))
                {
                    if (part.Length == 0) continue;
                    if (!PcbObjectTypes.TryGetValue(part.Trim(), out PCB.TObjectId id))
                        return "Error: unknown primitive type '" + part + "'.";
                    if (!ids.Contains(id)) ids.Add(id);
                }
            }
            else
            {
                ids.AddRange(new[] { PCB.TObjectId.eTrackObject, PCB.TObjectId.eViaObject, PCB.TObjectId.eArcObject, PCB.TObjectId.eFillObject, PCB.TObjectId.ePolyObject });
            }

            var victims = new List<IPCB_Primitive>();
            IPCB_BoardIterator it = null;
            try
            {
                it = CreateBoardIterator(board, ids.ToArray());
                if (it == null) return "Error: iterator creation failed.";
                object primObj = it.FirstPCBObject();
                while (primObj != null)
                {
                    var prim = primObj as IPCB_Primitive;
                    if (prim != null)
                    {
                        bool ok = (string.IsNullOrWhiteSpace(net) || string.Equals(NetNameOf(prim), net, StringComparison.OrdinalIgnoreCase))
                               && (string.IsNullOrWhiteSpace(layer) || LayerNameOf(prim).IndexOf(layer, StringComparison.OrdinalIgnoreCase) >= 0);
                        if (ok) victims.Add(prim);
                    }
                    primObj = it.NextPCBObject();
                }
            }
            catch (Exception ex) { LogCatch("PcbDeletePrimitives", ex); }
            finally { DestroyBoardIterator(board, it); }

            if (victims.Count == 0) return "No matching primitives found; nothing deleted.";

            return WithPcbEdit(board, () =>
            {
                foreach (var prim in victims)
                {
                    try { board.RemovePCBObject(prim); } catch (Exception ex) { LogCatch("PcbDeletePrimitives.Remove", ex); }
                }
                return "Deleted " + victims.Count + " primitive(s).";
            });
        }

        /// <summary>
        /// Adds a grid of stitching vias inside every polygon pour on the given net
        /// (default GND). Staggered grid, spacing_mm apart, vias connect the plane
        /// layers and shorten ground return paths. Skips vias outside the polygon.
        /// Returns the created count.
        /// </summary>
        public static string PcbAddStitchingVias(string net = "GND", double spacing_mm = 2.5, double via_size_mm = 0.6, double via_hole_mm = 0.3)
        {
            if (string.IsNullOrWhiteSpace(net)) return "Error: net is required (e.g. GND).";
            if (spacing_mm <= 0) return "Error: spacing_mm must be positive.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            double spacing = spacing_mm;
            var candidates = new List<double[]>();
            var polygons = new List<string>();

            ForEachPcbObject(board, PCB.TObjectId.ePolyObject, "PcbAddStitchingVias.Collect", prim =>
            {
                var poly = prim as IPCB_Polygon;
                if (poly == null) return true;
                if (!string.Equals(NetNameOf(poly), net, StringComparison.OrdinalIgnoreCase)) return true;

                var verts = ReadPolygonVerticesMm(poly);
                if (verts == null || verts.Count < 3) return true;
                polygons.Add(poly.GetType().Name);

                double minX = verts.Min(v => v[0]), maxX = verts.Max(v => v[0]);
                double minY = verts.Min(v => v[1]), maxY = verts.Max(v => v[1]);
                double inset = spacing / 2.0;
                double x0 = minX + inset, y0 = minY + inset;
                double stepX = spacing, stepY = spacing * 0.866; // staggered hex-ish rows

                for (int gy = 0; ; gy++)
                {
                    double y = y0 + gy * stepY;
                    if (y > maxY - inset) break;
                    double offsetX = (gy % 2 == 0) ? 0 : stepX / 2.0;
                    for (int gx = 0; ; gx++)
                    {
                        double x = x0 + offsetX + gx * stepX;
                        if (x > maxX - inset) break;
                        if (PointInPolygonMm(x, y, verts))
                        {
                            candidates.Add(new[] { x, y });
                            if (candidates.Count >= 1500) return false;
                        }
                    }
                }
                return true;
            });

            if (candidates.Count == 0)
                return "No polygon pour found on net '" + net + "'. Add a pour first (pcb_add_polygon) or check the net name.";

            return WithPcbEdit(board, () =>
            {
                IPCB_Net n = FindNet(board, net);
                int created = 0;
                foreach (var c in candidates)
                {
                    var via = (IPCB_Via)PcbCreate(PCB.TObjectId.eViaObject);
                    via.SetState_XLocation(MMsToCoord(c[0]));
                    via.SetState_YLocation(MMsToCoord(c[1]));
                    via.SetState_Size(MMsToCoord(via_size_mm));
                    via.SetState_HoleSize(MMsToCoord(via_hole_mm));
                    TrySetViaLayers(via);
                    if (n != null) via.SetState_Net(n);
                    board.AddPCBObject(via);
                    created++;
                }
                return "Added " + created + " stitching via(s) on net '" + net + "' (spacing " + spacing_mm + " mm, via " +
                    via_size_mm + "/" + via_hole_mm + " mm) inside " + polygons.Count + " polygon pour(s).";
            });
        }

        private static List<double[]> ReadPolygonVerticesMm(IPCB_Polygon poly)
        {
            var verts = new List<double[]>();
            try
            {
                int count = SafeInt(() => poly.GetState_PointCount());
                for (int i = 0; i < count; i++)
                {
                    PCB.IPolySegment seg = null;
                    try { seg = poly.Internal_GetState_Segments(i); } catch (Exception ex) { LogCatch("ReadPolygonVerticesMm." + i, ex); }
                    if (seg == null) continue;
                    verts.Add(new[] { CoordToMMs(seg.GetVx()), CoordToMMs(seg.GetVy()) });
                }
            }
            catch (Exception ex) { LogCatch("ReadPolygonVerticesMm", ex); }
            return verts;
        }

        private static bool PointInPolygonMm(double px, double py, List<double[]> pts)
        {
            bool inside = false;
            for (int i = 0, j = pts.Count - 1; i < pts.Count; j = i++)
            {
                double xi = pts[i][0], yi = pts[i][1];
                double xj = pts[j][0], yj = pts[j][1];
                if (((yi > py) != (yj > py)) && (px < (xj - xi) * (py - yi) / (yj - yi) + xi))
                    inside = !inside;
            }
            return inside;
        }

        /// <summary>
        /// Applies a batch of PCB edits atomically. ops is a JSON array of
        /// {"op":"pcb_add_track"|"pcb_add_via"|"pcb_add_polygon"|"pcb_move_component"|...}.
        /// dry_run=true validates without modifying the board.
        /// </summary>
        public static string PcbApplyEco(string ops, bool dry_run = false, bool stop_on_error = true)
        {
            List<object> list = ParseOps(ops);
            if (list == null) return "Error: ops must be a JSON array of op objects.";
            return EcoEngine.ApplyBatch(list, dry_run, stop_on_error);
        }
    }
}
