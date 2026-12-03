extern alias SDKInterfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using PCB;

namespace AI.Assistant
{
    /// <summary>
    /// PCB layer-stack editing: detailed stack read, adding/removing signal and plane
    /// layers, copper/dielectric properties, internal-plane nets, layer pairs and stack
    /// style. Every public static method with simple parameters is auto-registered as an
    /// MCP tool by <see cref="SdkToolGenerator"/>.
    /// </summary>
    public static partial class AltiumHelper
    {
        private static IPCB_LayerStackBase PcbMasterStack(IPCB_Board board)
        {
            try
            {
                object master = board.Internal_GetState_MasterStack();
                return master as IPCB_LayerStackBase;
            }
            catch (Exception ex) { LogCatch("PcbMasterStack", ex); return null; }
        }

        /// <summary>Stack layers in physical order (copper, dielectric, mechanical).</summary>
        private static List<object> PcbStackItems(IPCB_Board board)
        {
            var items = new List<object>();
            IPCB_LayerStackBase master = PcbMasterStack(board);
            if (master != null)
            {
                try
                {
                    int all = (int)PCB.TLayerClassID.eLayerClass_All;
                    object layer = master.Internal_First(all);
                    int guard = 0;
                    while (layer != null && guard++ < 200)
                    {
                        items.Add(layer);
                        layer = master.Internal_Next(all, layer);
                    }
                }
                catch (Exception ex) { LogCatch("PcbStackItems.Master", ex); }
            }
            if (items.Count == 0)
            {
                try
                {
                    var stack = board.Internal_GetState_LayerStack() as IPCB_LayerStack;
                    if (stack != null)
                    {
                        for (int i = 1; i <= 74; i++)
                        {
                            IPCB_LayerObject layer = null;
                            try { layer = stack.LayerObject((TV6_Layer)i); } catch (Exception ex) { Catch.Log(ex); }
                            if (layer != null) items.Add(layer);
                        }
                    }
                }
                catch (Exception ex) { LogCatch("PcbStackItems.Fallback", ex); }
            }
            return items;
        }

        private static string PcbLayerKind(object layer)
        {
            if (layer is IPCB_DielectricLayer) return "dielectric";
            if (layer is IPCB_InternalPlane) return "internal_plane";
            if (layer is IPCB_SignalLayer) return "signal";
            if (layer is IPCB_MechanicalLayer) return "mechanical";
            if (layer is IPCB_SolderMaskLayer) return "soldermask";
            return "other";
        }

        /// <summary>
        /// Detailed layer stack: physical order, kind, V6 id, copper thickness, dielectric
        /// material/height/constant, plane net, usage and the configured layer pairs.
        /// No arguments. Use the reported DielectricIndex with pcb_set_dielectric.
        /// </summary>
        public static List<Dictionary<string, object>> PcbGetLayerStack()
        {
            var result = new List<Dictionary<string, object>>();
            IPCB_Board board = GetCurrentBoard();
            if (board == null) return result;

            int dielectricIndex = 0;
            foreach (object layer in PcbStackItems(board))
            {
                var lo = layer as IPCB_LayerObject;
                var d = new Dictionary<string, object>
                {
                    ["Kind"] = PcbLayerKind(layer),
                    ["Name"] = lo == null ? SafeStr(() => Convert.ToString(layer)) : SafeStr(() => lo.GetState_LayerName())
                };
                if (lo != null)
                {
                    d["V6Layer"] = SafeInt(() => lo.Internal_V6_LayerID());
                    d["InStack"] = SafeBool(() => lo.IsInLayerStack());
                    d["UsedByPrims"] = SafeBool(() => lo.GetState_UsedByPrims());
                }
                TryRead(layer, "GetState_CopperThickness", v => d["CopperThickness_raw"] = v);
                if (layer is IPCB_DielectricLayer diel)
                {
                    d["DielectricIndex"] = dielectricIndex++;
                    d["Material"] = SafeStr(() => diel.GetState_DielectricMaterial());
                    d["Height_mm"] = Math.Round(CoordToMMs(SafeInt(() => diel.GetState_DielectricHeight())), 4);
                    d["DielectricConstant"] = SafeDouble(() => diel.GetState_DielectricConstant());
                }
                if (layer is IPCB_InternalPlane plane)
                    d["PlaneNet"] = SafeStr(() => plane.GetState_NetName());
                result.Add(d);
            }

            try
            {
                object stackObj = board.Internal_GetState_LayerStack();
                var v7 = stackObj as IPCB_LayerStack_V7;
                if (v7 != null)
                {
                    var style = new Dictionary<string, object>
                    {
                        ["Kind"] = "summary",
                        ["Name"] = "stack_style",
                        ["StackStyle"] = SafeInt(() => v7.Internal_GetState_LayerStackStyle()),
                        ["SignalLayers"] = SafeInt(() => v7.SignalLayerCount()),
                        ["LayersInStack"] = SafeInt(() => v7.LayersInStackCount())
                    };
                    result.Add(style);
                }
            }
            catch (Exception ex) { LogCatch("PcbGetLayerStack.Style", ex); }

            try
            {
                int pairs = board.GetState_DrillLayerPairsCount();
                for (int i = 0; i < pairs; i++)
                {
                    object pair = board.Internal_GetState_LayerPair(i);
                    var lo = pair as IPCB_DrillLayerPair;
                    if (lo == null) continue;
                    result.Add(new Dictionary<string, object>
                    {
                        ["Kind"] = "layer_pair",
                        ["Low"] = SafeStr(() => Convert.ToString(lo.GetState_LowLayer())),
                        ["High"] = SafeStr(() => Convert.ToString(lo.GetState_HighLayer()))
                    });
                }
            }
            catch (Exception ex) { LogCatch("PcbGetLayerStack.Pairs", ex); }
            return result;
        }

        private static bool PcbLayerExists(IPCB_Board board, string layerName, out IPCB_LayerObject layer)
        {
            layer = null;
            TV6_Layer resolved;
            if (!TryResolveLayer(layerName, out resolved)) return false;
            try
            {
                var stack = board.Internal_GetState_LayerStack() as IPCB_LayerStack;
                if (stack == null) return false;
                layer = stack.LayerObject(resolved);
                if (layer == null) return false;
                IPCB_LayerObject resolvedLayer = layer;
                bool inStack = SafeBool(() => resolvedLayer.IsInLayerStack());
                return inStack;
            }
            catch (Exception ex) { LogCatch("PcbLayerExists", ex); return false; }
        }

        /// <summary>Resolves a layer name without falling back to Top on an unknown name.</summary>
        private static bool TryResolveLayer(string name, out TV6_Layer layer)
        {
            layer = TV6_Layer.eV6_NoLayer;
            if (string.IsNullOrWhiteSpace(name)) return false;
            string n = name.Trim().Replace(" ", "").Replace("-", "").Replace("_", "");
            foreach (TV6_Layer candidate in Enum.GetValues(typeof(TV6_Layer)))
            {
                string shortName = LayerShortName(candidate);
                if (string.Equals(shortName, n, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(shortName.Replace("Layer", ""), n, StringComparison.OrdinalIgnoreCase))
                {
                    layer = candidate;
                    return true;
                }
            }
            if (n.Equals("top", StringComparison.OrdinalIgnoreCase)) { layer = TV6_Layer.eV6_TopLayer; return true; }
            if (n.Equals("bottom", StringComparison.OrdinalIgnoreCase) || n.Equals("bot", StringComparison.OrdinalIgnoreCase)) { layer = TV6_Layer.eV6_BottomLayer; return true; }
            if (n.Equals("keepout", StringComparison.OrdinalIgnoreCase)) { layer = TV6_Layer.eV6_KeepOutLayer; return true; }
            if (n.Equals("multilayer", StringComparison.OrdinalIgnoreCase)) { layer = TV6_Layer.eV6_MultiLayer; return true; }
            return false;
        }

        /// <summary>
        /// Adds a signal or plane layer to the stack. layerName: a free MidLayerN
        /// (MidLayer1..30) or InternalPlaneN (1..16). kind: signal|plane. For planes pass
        /// netName to assign the plane net. Fails when the layer is already in the stack.
        /// </summary>
        public static string PcbAddLayer(string layerName, string kind = "signal", string netName = null)
        {
            if (string.IsNullOrWhiteSpace(layerName)) return "Error: layerName is required.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            TV6_Layer resolved;
            if (!TryResolveLayer(layerName, out resolved)) return "Error: unknown layer '" + layerName + "'.";
            int v6 = (int)resolved;
            var v6Enum = resolved;
            bool isSignal = v6Enum >= TV6_Layer.eV6_MidLayer1 && v6Enum <= TV6_Layer.eV6_MidLayer30;
            bool isPlane = v6Enum >= TV6_Layer.eV6_InternalPlane1 && v6Enum <= TV6_Layer.eV6_InternalPlane16;
            if (!isSignal && !isPlane)
                return "Error: only MidLayer1..30 (signal) and InternalPlane1..16 (plane) layers can be added.";

            IPCB_LayerObject existing;
            if (PcbLayerExists(board, layerName, out existing))
                return "Error: layer '" + layerName + "' is already in the stack.";

            return WithPcbEdit(board, () =>
            {
                object stackV7Obj = board.Internal_GetState_LayerStack_V7();
                bool inserted = false;
                try
                {
                    var v7 = stackV7Obj as IPCB_LayerStack_V7;
                    if (v7 != null) { v7.InsertLayer(v6); inserted = true; }
                }
                catch (Exception ex) { LogCatch("PcbAddLayer.Insert", ex); }

                if (!inserted)
                {
                    try
                    {
                        object srv = GetPcbServerObject();
                        var utils = ((IPCB_ServerInterface)srv).Internal_LayerUtils() as IPCB_LayerUtils;
                        var master = board.Internal_GetState_MasterStack() as IPCB_MasterLayerStack;
                        if (utils != null && master != null)
                        {
                            IV7_Layer v7Layer = utils.Internal_FromString(LayerDisplayName(layerName));
                            if (v7Layer != null)
                            {
                                object created = master.Internal_CreateLayer(v7Layer);
                                if (created != null)
                                {
                                    master.Internal_InsertOnTop(created);
                                    inserted = true;
                                }
                            }
                        }
                    }
                    catch (Exception ex) { LogCatch("PcbAddLayer.Master", ex); }
                }
                if (!inserted) return "Error: this Altium version refused to add layer '" + layerName + "'.";

                try { board.SetState_LayerIsUsed(PcbV7Layer(board, layerName), true); } catch (Exception ex) { Catch.Log(ex); }
                if (isPlane && !string.IsNullOrWhiteSpace(netName))
                {
                    try
                    {
                        IV7_Layer v7Layer = PcbV7Layer(board, layerName);
                        if (v7Layer != null) board.SetState_InternalPlaneNetName(v7Layer, netName);
                    }
                    catch (Exception ex) { LogCatch("PcbAddLayer.PlaneNet", ex); }
                }
                try { board.ViewManager_UpdateLayerTabs(); } catch (Exception ex) { Catch.Log(ex); }
                try { board.ViewManager_FullUpdate(); } catch (Exception ex) { Catch.Log(ex); }
                return "Added " + (isPlane ? "plane" : "signal") + " layer '" + layerName + "'"
                    + (isPlane && !string.IsNullOrWhiteSpace(netName) ? " (net " + netName + ")" : "") + ".";
            });
        }

        /// <summary>Removes an inner signal/plane layer from the stack (Top/Bottom cannot be removed).</summary>
        public static string PcbRemoveLayer(string layerName)
        {
            if (string.IsNullOrWhiteSpace(layerName)) return "Error: layerName is required.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            TV6_Layer resolved;
            if (!TryResolveLayer(layerName, out resolved)) return "Error: unknown layer '" + layerName + "'.";
            int v6 = (int)resolved;
            var v6Enum = resolved;
            bool inner = (v6Enum >= TV6_Layer.eV6_MidLayer1 && v6Enum <= TV6_Layer.eV6_MidLayer30)
                || (v6Enum >= TV6_Layer.eV6_InternalPlane1 && v6Enum <= TV6_Layer.eV6_InternalPlane16);
            if (!inner) return "Error: only inner signal/plane layers can be removed (not Top/Bottom/mechanical).";

            IPCB_LayerObject layer;
            if (!PcbLayerExists(board, layerName, out layer))
                return "Error: layer '" + layerName + "' is not in the stack.";

            return WithPcbEdit(board, () =>
            {
                bool removed = false;
                try
                {
                    var v7 = board.Internal_GetState_LayerStack_V7() as IPCB_LayerStack_V7;
                    if (v7 != null) { v7.RemoveFromStack(layer); removed = true; }
                }
                catch (Exception ex) { LogCatch("PcbRemoveLayer.Remove", ex); }
                if (!removed)
                {
                    try
                    {
                        var master = board.Internal_GetState_MasterStack() as IPCB_MasterLayerStack;
                        if (master != null) removed = master.RemoveLayer(layer);
                    }
                    catch (Exception ex) { LogCatch("PcbRemoveLayer.Master", ex); }
                }
                if (!removed) return "Error: this Altium version refused to remove layer '" + layerName + "'.";
                try { board.SetState_LayerIsUsed(PcbV7Layer(board, layerName), false); } catch (Exception ex) { Catch.Log(ex); }
                try { board.ViewManager_UpdateLayerTabs(); } catch (Exception ex) { Catch.Log(ex); }
                try { board.ViewManager_FullUpdate(); } catch (Exception ex) { Catch.Log(ex); }
                return "Removed layer '" + layerName + "' from the stack.";
            });
        }

        /// <summary>
        /// Sets copper layer properties: copper thickness in micrometers (0 = leave
        /// unchanged) and/or a new display name (empty = leave unchanged).
        /// </summary>
        public static string PcbSetLayerProperty(string layerName, double copper_um = 0, string newName = null)
        {
            if (string.IsNullOrWhiteSpace(layerName)) return "Error: layerName is required.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            IPCB_LayerObject layer;
            if (!PcbLayerExists(board, layerName, out layer)) return "Error: layer '" + layerName + "' is not in the stack.";

            return WithPcbEdit(board, () =>
            {
                var report = new List<string>();
                if (!string.IsNullOrWhiteSpace(newName))
                {
                    try { layer.SetState_LayerName(newName); report.Add("name -> " + newName); }
                    catch (Exception ex) { LogCatch("PcbSetLayerProperty.Name", ex); }
                }
                if (copper_um > 0)
                {
                    // Copper thickness is exposed by version-specific helpers: try the
                    // property setter with internal coordinates, then a raw micrometer value.
                    bool ok = TrySetInt(layer, "SetState_CopperThickness", MMsToCoord(copper_um / 1000.0));
                    if (!ok) ok = TrySetInt(layer, "SetState_CopperThickness", (int)Math.Round(copper_um));
                    report.Add(ok ? "copper " + copper_um + " um" : "copper thickness not exposed by this SDK version");
                }
                try { board.ViewManager_FullUpdate(); } catch (Exception ex) { Catch.Log(ex); }
                return "Updated layer '" + layerName + "': " + string.Join(", ", report) + ".";
            });
        }

        /// <summary>
        /// Sets dielectric properties by DielectricIndex (from pcb_get_layer_stack):
        /// height_mm, material and dielectric constant (0/empty = leave unchanged).
        /// </summary>
        public static string PcbSetDielectric(int dielectricIndex, double height_mm = 0, string material = null, double dielectricConstant = 0)
        {
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            var dielectrics = PcbStackItems(board).OfType<IPCB_DielectricLayer>().ToList();
            if (dielectricIndex < 0 || dielectricIndex >= dielectrics.Count)
                return "Error: dielectricIndex out of range (0.." + Math.Max(0, dielectrics.Count - 1) + ").";
            IPCB_DielectricLayer diel = dielectrics[dielectricIndex];

            return WithPcbEdit(board, () =>
            {
                var report = new List<string>();
                if (height_mm > 0)
                {
                    try { diel.SetState_DielectricHeight(MMsToCoord(height_mm)); report.Add("height " + height_mm + " mm"); }
                    catch (Exception ex) { LogCatch("PcbSetDielectric.Height", ex); }
                }
                if (!string.IsNullOrWhiteSpace(material))
                {
                    try { diel.SetState_DielectricMaterial(material); report.Add("material " + material); }
                    catch (Exception ex) { LogCatch("PcbSetDielectric.Material", ex); }
                }
                if (dielectricConstant > 0)
                {
                    try { diel.SetState_DielectricConstant(dielectricConstant); report.Add("Dk " + dielectricConstant); }
                    catch (Exception ex) { LogCatch("PcbSetDielectric.Dk", ex); }
                }
                return "Updated dielectric " + dielectricIndex + ": " + string.Join(", ", report) + ".";
            });
        }

        /// <summary>Assigns the net of an internal plane layer (layerName = InternalPlaneN or its display name).</summary>
        public static string PcbSetInternalPlaneNet(string layerName, string netName)
        {
            if (string.IsNullOrWhiteSpace(layerName)) return "Error: layerName is required.";
            if (string.IsNullOrWhiteSpace(netName)) return "Error: netName is required.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            IPCB_LayerObject layer;
            if (!PcbLayerExists(board, layerName, out layer)) return "Error: layer '" + layerName + "' is not in the stack.";
            if (!(layer is IPCB_InternalPlane)) return "Error: layer '" + layerName + "' is not an internal plane.";

            return WithPcbEdit(board, () =>
            {
                IV7_Layer v7 = layer.Internal_V7_LayerID();
                if (v7 == null) return "Error: could not resolve the plane layer.";
                board.SetState_InternalPlaneNetName(v7, netName);
                return "Assigned net '" + netName + "' to plane '" + layerName + "'.";
            });
        }

        /// <summary>Starts a drill layer pair (e.g. blind/buried vias between two layers).</summary>
        public static string PcbAddLayerPair(string lowLayer, string highLayer)
        {
            if (string.IsNullOrWhiteSpace(lowLayer) || string.IsNullOrWhiteSpace(highLayer))
                return "Error: lowLayer and highLayer are required.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            return WithPcbEdit(board, () =>
            {
                IV7_Layer low = PcbV7Layer(board, lowLayer);
                IV7_Layer high = PcbV7Layer(board, highLayer);
                if (low == null) return "Error: unknown layer '" + lowLayer + "'.";
                if (high == null) return "Error: unknown layer '" + highLayer + "'.";
                board.AddLayerPair(low, high);
                return "Added drill layer pair " + lowLayer + " / " + highLayer + ".";
            });
        }

        /// <summary>Sets the stack style: pairs|inside_pairs|buildup|custom.</summary>
        public static string PcbSetStackStyle(string style)
        {
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            int value;
            switch ((style ?? "").Trim().ToLowerInvariant())
            {
                case "inside_pairs": case "insidepress": value = (int)PCB.TLayerStackStyle.eLayerStacks_InsidePairs; break;
                case "buildup": value = (int)PCB.TLayerStackStyle.eLayerStackBuildup; break;
                case "custom": value = (int)PCB.TLayerStackStyle.eLayerStackCustom; break;
                default: value = (int)PCB.TLayerStackStyle.eLayerStack_Pairs; break;
            }
            return WithPcbEdit(board, () =>
            {
                var v7 = board.Internal_GetState_LayerStack_V7() as IPCB_LayerStack_V7;
                if (v7 == null) return "Error: layer stack is not accessible.";
                v7.SetState_LayerStackStyle(value);
                return "Set stack style to " + style + ".";
            });
        }

        // ------------------------------------------------------------------ small helpers

        private static string LayerDisplayName(string layerName)
        {
            TV6_Layer layer = (TV6_Layer)LayerFromName(layerName);
            if (layer >= TV6_Layer.eV6_MidLayer1 && layer <= TV6_Layer.eV6_MidLayer30)
                return "Mid Layer " + ((int)layer - (int)TV6_Layer.eV6_MidLayer1 + 1);
            if (layer >= TV6_Layer.eV6_InternalPlane1 && layer <= TV6_Layer.eV6_InternalPlane16)
                return "Internal Plane " + ((int)layer - (int)TV6_Layer.eV6_InternalPlane1 + 1);
            if (layer == TV6_Layer.eV6_TopLayer) return "Top Layer";
            if (layer == TV6_Layer.eV6_BottomLayer) return "Bottom Layer";
            return layerName;
        }

        private static bool TrySetInt(object target, string method, int value)
        {
            try
            {
                MethodInfo m = target.GetType().GetMethod(method, new[] { typeof(int) });
                if (m == null) return false;
                m.Invoke(target, new object[] { value });
                return true;
            }
            catch (Exception ex) { Catch.Log(ex); return false; }
        }

        private static double SafeDouble(Func<double> get)
        {
            try { return get(); } catch { return 0; }
        }
    }
}
