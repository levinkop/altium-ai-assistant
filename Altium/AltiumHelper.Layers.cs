using System;
using System.Collections.Generic;
using System.Linq;
using PCB;

namespace AI.Assistant
{
    /// <summary>
    /// PCB layer control (visibility) and net-class management. Mirrors the view/class
    /// manipulation patterns of the read tools in AltiumHelper.Pcb.cs / PcbRead.cs.
    /// Layer names accept the canonical Altium spelling ("Top Layer", "Mechanical 1")
    /// as well as the short enum forms ("TopLayer", "Mech1").
    /// </summary>
    public static partial class AltiumHelper
    {
        private static object GetLayerUtils()
        {
            try
            {
                object srv = GetPcbServerObject();
                if (srv == null) return null;
                return ((IPCB_ServerInterface)srv).Internal_LayerUtils();
            }
            catch (Exception ex) { LogCatch("GetLayerUtils", ex); return null; }
        }

        private static string CanonicalLayerName(string name)
        {
            string n = (name ?? "").Trim();
            switch (n)
            {
                case "TopLayer": return "Top Layer";
                case "BottomLayer": return "Bottom Layer";
                case "MultiLayer": return "Multi Layer";
                case "KeepOutLayer":
                case "KeepOut":
                case "Keep-Out": return "Keep-Out Layer";
                case "TopOverlay": return "Top Overlay";
                case "BottomOverlay": return "Bottom Overlay";
                case "TopPaste": return "Top Paste";
                case "BottomPaste": return "Bottom Paste";
                case "TopSolder":
                case "TopSolderMask": return "Top Solder";
                case "BottomSolder":
                case "BottomSolderMask": return "Bottom Solder";
                case "DrillGuide": return "Drill Guide";
                case "DrillDrawing": return "Drill Drawing";
            }
            if (n.StartsWith("MidLayer", StringComparison.Ordinal))
                return "Mid-Layer " + n.Substring(8);
            if (n.StartsWith("InternalPlane", StringComparison.Ordinal))
                return "Internal Plane " + n.Substring(13);
            if (n.StartsWith("Mechanical", StringComparison.Ordinal))
                return "Mechanical " + n.Substring(10);
            if (n.StartsWith("Mech", StringComparison.Ordinal))
                return "Mechanical " + n.Substring(4);
            return n;
        }

        private static IV7_Layer LayerV7ByName(string layerName)
        {
            var utils = GetLayerUtils() as IPCB_LayerUtils;
            if (utils == null) return null;
            try
            {
                IV7_Layer v7 = utils.Internal_FromString(CanonicalLayerName(layerName));
                if (v7 != null) return v7;
                return utils.Internal_FromString(layerName);
            }
            catch (Exception ex) { LogCatch("LayerV7ByName", ex); return null; }
        }

        /// <summary>Sets the display (visibility) state of the given PCB layers.</summary>
        public static string PcbSetLayerVisibility(string layerNames, bool visible)
        {
            List<string> names = ParseStringList(layerNames);
            if (names.Count == 0) return "Error: layerNames must be a JSON array of layer names (e.g. [\"Top Layer\",\"Mechanical 1\"]).";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            var changed = new List<string>();
            var notFound = new List<string>();
            foreach (string name in names)
            {
                IV7_Layer v7 = LayerV7ByName(name);
                if (v7 == null) { notFound.Add(name); continue; }
                try
                {
                    board.SetState_LayerIsDisplayed(v7, visible);
                    changed.Add(CanonicalLayerName(name));
                }
                catch (Exception ex) { LogCatch("PcbSetLayerVisibility", ex); notFound.Add(name); }
            }

            try { board.ViewManager_FullUpdate(); } catch (Exception ex) { Catch.Log(ex); }
            try { board.Update_PCBGraphicalView(false, true); } catch (Exception ex) { Catch.Log(ex); }
            try { DXP.Utils.RunCommand("PCB:Zoom", "Action=Redraw"); } catch (Exception ex) { Catch.Log(ex); }

            return DesignJson.ToJson(new Dictionary<string, object>
            {
                ["visible"] = visible,
                ["changed_count"] = changed.Count,
                ["layers"] = changed,
                ["not_found"] = notFound
            });
        }

        private static List<string> CommonLayerNames()
        {
            var names = new List<string>
            {
                "Top Layer", "Bottom Layer", "Top Overlay", "Bottom Overlay",
                "Top Paste", "Bottom Paste", "Top Solder", "Bottom Solder",
                "Multi Layer", "Keep-Out Layer", "Drill Guide", "Drill Drawing"
            };
            for (int i = 1; i <= 32; i++) names.Add("Mid-Layer " + i);
            for (int i = 1; i <= 16; i++) names.Add("Internal Plane " + i);
            for (int i = 1; i <= 32; i++) names.Add("Mechanical " + i);
            return names;
        }

        /// <summary>
        /// Reports the current display state of PCB layers. With no layerNames, returns the
        /// common layer set (signal/plane/special/mechanical). layerNames = JSON array to
        /// query a subset. Layer entries Altium cannot resolve are reported as not_found.
        /// </summary>
        public static List<Dictionary<string, object>> PcbGetLayerVisibility(string layerNames = "")
        {
            var result = new List<Dictionary<string, object>>();
            IPCB_Board board = GetCurrentBoard();
            if (board == null) return result;

            List<string> names = ParseStringList(layerNames);
            bool all = names.Count == 0;
            foreach (string name in all ? CommonLayerNames() : names)
            {
                IV7_Layer v7 = LayerV7ByName(name);
                if (v7 == null)
                {
                    if (!all) result.Add(new Dictionary<string, object> { ["layer"] = name, ["not_found"] = true });
                    continue;
                }
                bool displayed = false;
                try { displayed = board.GetState_LayerIsDisplayed(v7); } catch (Exception ex) { LogCatch("PcbGetLayerVisibility", ex); }
                result.Add(new Dictionary<string, object>
                {
                    ["layer"] = CanonicalLayerName(name),
                    ["visible"] = displayed
                });
            }
            return result;
        }

        /// <summary>
        /// Creates a new net class on the PCB (or reuses an existing one with the same name)
        /// and adds the given nets to it. netNames = JSON array of net names; nets that do not
        /// exist on the board are reported in missing_nets without failing the batch.
        /// </summary>
        public static string PcbCreateNetClass(string className, string netNames)
        {
            if (string.IsNullOrWhiteSpace(className)) return "Error: className is required.";
            List<string> names = ParseStringList(netNames);
            if (names.Count == 0) return "Error: netNames must be a JSON array of net names.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            return WithPcbEdit(board, () =>
            {
                IPCB_ObjectClass cls = FindNetClass(board, className);
                bool created = false;
                if (cls == null)
                {
                    object srv = GetPcbServerObject();
                    object o = ((IPCB_ServerInterface)srv).Internal_PCBClassFactoryByClassMember((int)PCB.TClassMemberKind.eClassMemberKind_Net);
                    cls = o as IPCB_ObjectClass;
                    if (cls == null) return "Error: failed to create the net class object.";
                    try { cls.SetState_SuperClass(false); } catch (Exception ex) { Catch.Log(ex); }
                    try { cls.SetState_Name(className); } catch (Exception ex) { Catch.Log(ex); }
                    board.AddPCBObject(cls);
                    created = true;
                }

                int added = 0;
                var missing = new List<string>();
                foreach (string n in names)
                {
                    if (FindNet(board, n) == null) { missing.Add(n); continue; }
                    try
                    {
                        cls.AddMemberByName(n);
                        if (!cls.IsMember(n)) { missing.Add(n); continue; }
                        added++;
                    }
                    catch (Exception ex) { LogCatch("PcbCreateNetClass.Add", ex); missing.Add(n); }
                }

                return DesignJson.ToJson(new Dictionary<string, object>
                {
                    ["success"] = true,
                    ["class_name"] = className,
                    ["class_created"] = created,
                    ["nets_added"] = added,
                    ["missing_nets"] = missing
                });
            });
        }

        private static IPCB_ObjectClass FindNetClass(IPCB_Board board, string className)
        {
            IPCB_ObjectClass found = null;
            ForEachPcbObject(board, PCB.TObjectId.eClassObject, "FindNetClass", prim =>
            {
                var cls = prim as IPCB_ObjectClass;
                if (cls == null) return true;
                bool isNetClass = false;
                try { isNetClass = cls.Internal_GetState_MemberKind() == (int)PCB.TClassMemberKind.eClassMemberKind_Net; } catch (Exception ex) { Catch.Log(ex); }
                if (isNetClass && string.Equals(SafeStr(() => cls.GetState_Name()), className, StringComparison.OrdinalIgnoreCase))
                {
                    found = cls;
                    return false;
                }
                return true;
            });
            return found;
        }
    }
}
