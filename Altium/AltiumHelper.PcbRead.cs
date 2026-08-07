extern alias SDKInterfaces;
using System;
using System.Collections.Generic;
using PCB;

namespace AI.Assistant
{
    /// <summary>
    /// Extended PCB reading tools: primitives with filters and paging, layer stackup,
    /// board shape, net details, unrouted connections, rules, classes, diff pairs.
    /// All coordinates are reported in millimeters.
    /// </summary>
    public static partial class AltiumHelper
    {
        private static readonly Dictionary<string, PCB.TObjectId> PcbObjectTypes =
            new Dictionary<string, PCB.TObjectId>(StringComparer.OrdinalIgnoreCase)
            {
                ["arc"] = PCB.TObjectId.eArcObject,
                ["pad"] = PCB.TObjectId.ePadObject,
                ["via"] = PCB.TObjectId.eViaObject,
                ["track"] = PCB.TObjectId.eTrackObject,
                ["text"] = PCB.TObjectId.eTextObject,
                ["fill"] = PCB.TObjectId.eFillObject,
                ["connection"] = PCB.TObjectId.eConnectionObject,
                ["net"] = PCB.TObjectId.eNetObject,
                ["component"] = PCB.TObjectId.eComponentObject,
                ["poly"] = PCB.TObjectId.ePolyObject,
                ["polygon"] = PCB.TObjectId.ePolyObject,
                ["region"] = PCB.TObjectId.eRegionObject,
                ["componentbody"] = PCB.TObjectId.eComponentBodyObject,
                ["dimension"] = PCB.TObjectId.eDimensionObject,
                ["coordinate"] = PCB.TObjectId.eCoordinateObject,
                ["class"] = PCB.TObjectId.eClassObject,
                ["rule"] = PCB.TObjectId.eRuleObject,
                ["fromto"] = PCB.TObjectId.eFromToObject,
                ["diffpair"] = PCB.TObjectId.eDifferentialPairObject,
                ["violation"] = PCB.TObjectId.eViolationObject,
                ["splitplane"] = PCB.TObjectId.eSplitPlaneObject
            };

        internal static string LayerNameOf(IPCB_Primitive prim)
        {
            try
            {
                TV6_Layer l = IPCB_PrimitiveHelper.GetState_Layer(prim);
                return LayerShortName(l);
            }
            catch { return ""; }
        }

        internal static string LayerShortName(TV6_Layer l)
        {
            string n = l.ToString();
            return n.StartsWith("eV6_", StringComparison.Ordinal) ? n.Substring(4) : n;
        }

        internal static string NetNameOf(IPCB_Primitive prim)
        {
            try
            {
                IPCB_Net net = IPCB_PrimitiveHelper.GetState_Net(prim);
                return net == null ? "" : (net.GetState_Name() ?? "");
            }
            catch { return ""; }
        }

        internal static Dictionary<string, object> BBoxMm(IPCB_Primitive prim)
        {
            var d = new Dictionary<string, object>();
            try
            {
                ICoordRect r = prim.Internal_BoundingRectangle();
                if (r != null)
                {
                    d["x1"] = CoordToMMs(r.GetX1());
                    d["y1"] = CoordToMMs(r.GetY1());
                    d["x2"] = CoordToMMs(r.GetX2());
                    d["y2"] = CoordToMMs(r.GetY2());
                }
            }
            catch (Exception ex) { Catch.Log(ex); }
            return d;
        }

        /// <summary>
        /// Lists PCB primitives with optional filters. type: track|via|pad|arc|fill|text|
        /// poly|region|net|component|connection|rule|class|diffpair|violation|splitplane
        /// (empty = all electrical: track,via,pad,arc,fill). layer/net: substring match.
        /// Paged: pass cursor (from next_cursor) and page_size.
        /// </summary>
        public static Dictionary<string, object> PcbListPrimitives(string type = null, string layer = null, string net = null, string cursor = null, int page_size = 0)
        {
            var args = new Dictionary<string, object> { ["cursor"] = cursor, ["page_size"] = page_size };
            IPCB_Board board = GetCurrentBoard();
            if (board == null)
                return new Dictionary<string, object> { ["error"] = "No PCB board open." };

            var ids = new List<PCB.TObjectId>();
            if (string.IsNullOrWhiteSpace(type))
            {
                ids.Add(PCB.TObjectId.eTrackObject);
                ids.Add(PCB.TObjectId.eViaObject);
                ids.Add(PCB.TObjectId.ePadObject);
                ids.Add(PCB.TObjectId.eArcObject);
                ids.Add(PCB.TObjectId.eFillObject);
            }
            else
            {
                foreach (string part in type.Split(',', ' '))
                {
                    if (part.Length == 0) continue;
                    if (!PcbObjectTypes.TryGetValue(part.Trim(), out PCB.TObjectId id))
                        return new Dictionary<string, object> { ["error"] = "Unknown primitive type '" + part + "'. Known: " + string.Join(", ", PcbObjectTypes.Keys) };
                    if (!ids.Contains(id)) ids.Add(id);
                }
            }

            var all = new List<Dictionary<string, object>>();
            IPCB_BoardIterator it = null;
            try
            {
                it = CreateBoardIterator(board, ids.ToArray());
                if (it == null) return new Dictionary<string, object> { ["error"] = "Iterator creation failed." };
                object primObj = it.FirstPCBObject();
                while (primObj != null)
                {
                    var prim = primObj as IPCB_Primitive;
                    if (prim != null)
                    {
                        string layerName = LayerNameOf(prim);
                        string netName = NetNameOf(prim);
                        bool ok = (string.IsNullOrEmpty(layer) || layerName.IndexOf(layer, StringComparison.OrdinalIgnoreCase) >= 0)
                               && (string.IsNullOrEmpty(net) || netName.IndexOf(net, StringComparison.OrdinalIgnoreCase) >= 0);
                        if (ok)
                        {
                            var d = new Dictionary<string, object>
                            {
                                ["ObjectId"] = prim.GetState_ObjectIDString() ?? "",
                                ["Layer"] = layerName,
                                ["Net"] = netName
                            };
                            foreach (var kvp in BBoxMm(prim)) d["bbox_" + kvp.Key] = kvp.Value;
                            d["Selected"] = SafeBool(() => prim.GetState_Selected());
                            all.Add(d);
                        }
                    }
                    primObj = it.NextPCBObject();
                }
            }
            catch (Exception ex) { LogCatch("PcbListPrimitives", ex); }
            finally { DestroyBoardIterator(board, it); }

            return Paging.Wrap(all, args);
        }

        /// <summary>Layer stackup: layer name, kind, copper thickness (um), dielectric material/height.</summary>
        public static List<Dictionary<string, object>> PcbGetStackup()
        {
            var result = new List<Dictionary<string, object>>();
            IPCB_Board board = GetCurrentBoard();
            if (board == null) return result;
            try
            {
                object stackObj = board.GetState_LayerStack();
                var stack = stackObj as IPCB_LayerStack;
                if (stack == null) return result;

                for (int i = 1; i <= 74; i++)
                {
                    IPCB_LayerObject layer = null;
                    try { layer = (IPCB_LayerObject)stack.LayerObject((TV6_Layer)i); } catch (Exception ex) { Catch.Log(ex); }
                    if (layer == null) continue;
                    string name = SafeStr(() => layer.GetState_LayerName());
                    if (string.IsNullOrEmpty(name)) continue;

                    var d = new Dictionary<string, object>
                    {
                        ["Name"] = name,
                        ["LayerId"] = LayerShortName((TV6_Layer)i),
                        ["UsedByPrims"] = SafeBool(() => layer.GetState_UsedByPrims())
                    };
                    if (layer is IPCB_SignalLayer) d["Kind"] = "signal";
                    else if (layer is IPCB_InternalPlane) d["Kind"] = "internal_plane";
                    else if (layer is IPCB_DielectricLayer) d["Kind"] = "dielectric";
                    else if (layer is IPCB_MechanicalLayer) d["Kind"] = "mechanical";
                    else d["Kind"] = "other";

                    TryRead(layer, "GetState_CopperThickness", v => d["CopperThickness"] = v);
                    if (layer is IPCB_DielectricLayer diel)
                    {
                        d["DielectricMaterial"] = SafeStr(() => diel.GetState_DielectricMaterial());
                        d["DielectricHeight_mm"] = Math.Round(CoordToMMs(SafeInt(() => diel.GetState_DielectricHeight())), 4);
                    }
                    if (layer is IPCB_InternalPlane plane)
                        d["PlaneNet"] = SafeStr(() => plane.GetState_NetName());
                    result.Add(d);
                }
            }
            catch (Exception ex) { LogCatch("PcbGetStackup", ex); }
            return result;
        }

        private static void TryRead(object target, string method, Action<object> set)
        {
            try
            {
                var m = target.GetType().GetMethod(method);
                if (m == null) return;
                object v = m.Invoke(target, null);
                if (v != null) set(v);
            }
            catch (Exception ex) { Catch.Log(ex); }
        }

        /// <summary>Board outline geometry: bounding box, vertex count, plus keepout primitive count.</summary>
        public static List<Dictionary<string, object>> PcbGetBoardShape()
        {
            var result = new List<Dictionary<string, object>>();
            IPCB_Board board = GetCurrentBoard();
            if (board == null) return result;

            var info = new Dictionary<string, object>();
            AddBoardDimensions(info, board);
            result.Add(info);

            int keepouts = 0;
            ForEachPcbObject(board, PCB.TObjectId.eTrackObject, "PcbGetBoardShape.Keepouts", prim =>
            {
                if (SafeBool(() => prim.GetState_IsKeepout())) keepouts++;
                return true;
            });
            info["KeepoutTracks"] = keepouts;
            return result;
        }

        /// <summary>Details of one net: pin count, via count, routed length (mm), diff pair membership.</summary>
        public static List<Dictionary<string, object>> PcbGetNetInfo(string netName)
        {
            var result = new List<Dictionary<string, object>>();
            if (string.IsNullOrWhiteSpace(netName))
            {
                result.Add(new Dictionary<string, object> { ["error"] = "netName is required" });
                return result;
            }
            IPCB_Board board = GetCurrentBoard();
            if (board == null)
            {
                result.Add(new Dictionary<string, object> { ["error"] = "No PCB board open." });
                return result;
            }

            IPCB_Net found = null;
            ForEachPcbObject(board, PCB.TObjectId.eNetObject, "PcbGetNetInfo", prim =>
            {
                var net = prim as IPCB_Net;
                if (net != null && string.Equals(SafeStr(() => net.GetState_Name()), netName, StringComparison.OrdinalIgnoreCase))
                {
                    found = net;
                    return false;
                }
                return true;
            });

            if (found == null)
            {
                result.Add(new Dictionary<string, object> { ["error"] = "Net '" + netName + "' not found on the board." });
                return result;
            }

            double routedMm = Math.Round(CoordToMMs(SafeInt(() => found.GetState_RoutedLength())), 3);
            result.Add(new Dictionary<string, object>
            {
                ["Name"] = SafeStr(() => found.GetState_Name()),
                ["PinCount"] = SafeInt(() => found.GetState_PinCount()),
                ["ViaCount"] = SafeInt(() => found.GetState_ViaCount()),
                ["RoutedLength_mm"] = routedMm,
                ["InDifferentialPair"] = SafeBool(() => found.GetState_InDifferentialPair()),
                ["RoutedLength_mils"] = Math.Round(routedMm * 39.37007874, 2)
            });
            return result;
        }

        /// <summary>
        /// Unrouted connections (ratsnest): net, from/to pads. Empty list = fully routed board.
        /// </summary>
        public static List<Dictionary<string, object>> PcbListUnrouted()
        {
            var result = new List<Dictionary<string, object>>();
            IPCB_Board board = GetCurrentBoard();
            if (board == null) return result;

            ForEachPcbObject(board, PCB.TObjectId.eFromToObject, "PcbListUnrouted.FromTo", prim =>
            {
                var ft = prim as IPCB_FromTo;
                if (ft == null) return true;
                string net = "";
                string from = DescribePad(IPCB_FromToHelper.GetFromPad(ft));
                string to = DescribePad(IPCB_FromToHelper.GetToPad(ft));
                try { net = IPCB_FromToHelper.GetNet(ft)?.GetState_Name() ?? ""; } catch (Exception ex) { Catch.Log(ex); }
                result.Add(new Dictionary<string, object>
                {
                    ["Net"] = net,
                    ["From"] = from,
                    ["To"] = to
                });
                return true;
            });

            if (result.Count == 0)
            {
                ForEachPcbObject(board, PCB.TObjectId.eConnectionObject, "PcbListUnrouted.Conn", prim =>
                {
                    result.Add(new Dictionary<string, object>
                    {
                        ["Net"] = NetNameOf(prim),
                        ["Info"] = SafeStr(() => prim.GetState_DescriptorString())
                    });
                    return true;
                });
            }
            return result;
        }

        private static string DescribePad(IPCB_Pad pad)
        {
            if (pad == null) return "";
            try
            {
                string comp = "";
                var c = IPCB_PrimitiveHelper.GetState_Component(pad);
                if (c != null)
                {
                    try { comp = c.GetState_Name()?.GetState_Text() ?? ""; } catch (Exception ex) { Catch.Log(ex); }
                }
                return comp + "." + (pad.GetState_Name() ?? "");
            }
            catch { return ""; }
        }

        /// <summary>All design rules on the board: name, kind, scopes, priority, DRC-enabled flag.</summary>
        public static List<Dictionary<string, object>> PcbListRules()
        {
            var result = new List<Dictionary<string, object>>();
            IPCB_Board board = GetCurrentBoard();
            if (board == null) return result;

            ForEachPcbObject(board, PCB.TObjectId.eRuleObject, "PcbListRules", prim =>
            {
                var rule = prim as IPCB_Rule;
                if (rule == null) return true;
                int kind = SafeInt(() => rule.Internal_GetState_RuleKind());
                string kindName = kind >= 0 && kind <= 66 ? ((PCB.TRuleKind)kind).ToString() : kind.ToString();
                result.Add(new Dictionary<string, object>
                {
                    ["Name"] = SafeStr(() => rule.GetState_Name()),
                    ["Kind"] = kindName,
                    ["Scope1"] = SafeStr(() => rule.GetState_Scope1Expression()),
                    ["Scope2"] = SafeStr(() => rule.GetState_Scope2Expression()),
                    ["Priority"] = (int)SafeInt(() => rule.Priority()),
                    ["DRCEnabled"] = SafeBool(() => rule.GetState_DRCEnabled()),
                    ["Summary"] = SafeStr(() => rule.GetState_DataSummaryString()),
                    ["UniqueId"] = SafeStr(() => rule.GetState_UniqueId())
                });
                return true;
            });
            return result;
        }

        /// <summary>Differential pairs defined on the board: name, positive/negative nets.</summary>
        public static List<Dictionary<string, object>> PcbListDiffPairs()
        {
            var result = new List<Dictionary<string, object>>();
            IPCB_Board board = GetCurrentBoard();
            if (board == null) return result;

            ForEachPcbObject(board, PCB.TObjectId.eDifferentialPairObject, "PcbListDiffPairs", prim =>
            {
                var dp = prim as IPCB_DifferentialPair;
                if (dp == null) return true;
                string pos = "", neg = "";
                try { pos = (dp.Internal_GetState_PositiveNet() as IPCB_Net)?.GetState_Name() ?? ""; } catch (Exception ex) { Catch.Log(ex); }
                try { neg = (dp.Internal_GetState_NegativeNet() as IPCB_Net)?.GetState_Name() ?? ""; } catch (Exception ex) { Catch.Log(ex); }
                result.Add(new Dictionary<string, object>
                {
                    ["Name"] = SafeStr(() => dp.GetState_Name()),
                    ["PositiveNet"] = pos,
                    ["NegativeNet"] = neg
                });
                return true;
            });
            return result;
        }

        /// <summary>Object classes (net/component/layer classes): name, member kind, member names.</summary>
        public static List<Dictionary<string, object>> PcbListClasses()
        {
            var result = new List<Dictionary<string, object>>();
            IPCB_Board board = GetCurrentBoard();
            if (board == null) return result;

            ForEachPcbObject(board, PCB.TObjectId.eClassObject, "PcbListClasses", prim =>
            {
                var cls = prim as IPCB_ObjectClass;
                if (cls == null) return true;
                var members = new List<string>();
                for (int i = 0; i < 10000; i++)
                {
                    string m;
                    try { m = cls.GetState_MemberName(i); } catch { break; }
                    if (string.IsNullOrEmpty(m)) break;
                    members.Add(m);
                    if (members.Count >= 500) break;
                }
                result.Add(new Dictionary<string, object>
                {
                    ["Name"] = SafeStr(() => cls.GetState_Name()),
                    ["MemberKind"] = SafeInt(() => cls.Internal_GetState_MemberKind()),
                    ["Members"] = members
                });
                return true;
            });
            return result;
        }

        /// <summary>
        /// Full details of one PCB component: footprint, position, pads (name, net, position,
        /// size, hole, layer), rotation, height.
        /// </summary>
        public static List<Dictionary<string, object>> PcbGetComponentInfo(string designator)
        {
            var result = new List<Dictionary<string, object>>();
            if (string.IsNullOrWhiteSpace(designator))
            {
                result.Add(new Dictionary<string, object> { ["error"] = "designator is required" });
                return result;
            }
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null)
            {
                result.Add(new Dictionary<string, object> { ["error"] = err });
                return result;
            }

            IPCB_Component comp = FindPcbComponent(board, designator);
            if (comp == null)
            {
                result.Add(new Dictionary<string, object> { ["error"] = "Component '" + designator + "' not found on the PCB." });
                return result;
            }

            var info = new Dictionary<string, object>
            {
                ["Designator"] = designator,
                ["Comment"] = SafeStr(() => comp.GetState_Comment().GetState_Text()),
                ["Footprint"] = SafeStr(() => comp.GetState_Pattern()),
                ["SourceLib"] = SafeStr(() => comp.GetState_SourceFootprintLibrary()),
                ["Layer"] = LayerShortName((TV6_Layer)comp.Internal_GetState_Layer()),
                ["X_mm"] = CoordToMMs(comp.GetState_XLocation()),
                ["Y_mm"] = CoordToMMs(comp.GetState_YLocation()),
                ["Rotation"] = SafeInt(() => (int)comp.GetState_Rotation()),
                ["Height_mm"] = Math.Round(CoordToMMs(SafeInt(() => comp.GetState_Height())), 3),
                ["Description"] = SafeStr(() => comp.GetState_SourceDescription())
            };

            var pads = new List<Dictionary<string, object>>();
            ForEachPcbObject(board, PCB.TObjectId.ePadObject, "PcbGetComponentInfo.Pads", prim =>
            {
                var pad = prim as IPCB_Pad;
                if (pad == null) return true;
                try
                {
                    var owner = IPCB_PrimitiveHelper.GetState_Component(pad);
                    if (owner == null || !ReferenceEquals(owner, comp)) return true;
                }
                catch { return true; }

                pads.Add(new Dictionary<string, object>
                {
                    ["Name"] = SafeStr(() => pad.GetState_Name()),
                    ["Net"] = NetNameOf(pad),
                    ["X_mm"] = CoordToMMs(pad.GetState_XLocation()),
                    ["Y_mm"] = CoordToMMs(pad.GetState_YLocation()),
                    ["SizeX_mm"] = Math.Round(CoordToMMs(pad.GetState_TopXSize()), 3),
                    ["SizeY_mm"] = Math.Round(CoordToMMs(pad.GetState_TopYSize()), 3),
                    ["Hole_mm"] = Math.Round(CoordToMMs(pad.GetState_HoleSize()), 3),
                    ["SMD"] = SafeBool(() => pad.IsSurfaceMount()),
                    ["Layer"] = LayerNameOf(pad)
                });
                return true;
            });
            info["Pads"] = pads;
            info["PadCount"] = pads.Count;

            result.Add(info);
            return result;
        }

        /// <summary>Measures the distance between two board points (mm input, mm result).</summary>
        public static string PcbMeasureDistance(double x1_mm, double y1_mm, double x2_mm, double y2_mm)
        {
            double dx = x2_mm - x1_mm, dy = y2_mm - y1_mm;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            return Math.Round(dist, 3) + " mm (" + Math.Round(dist * 39.37007874, 2) + " mils)";
        }
    }
}
