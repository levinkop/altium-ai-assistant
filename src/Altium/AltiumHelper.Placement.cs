extern alias SDKInterfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using PCB;

namespace AI.Assistant
{
    /// <summary>
    /// Placement tooling: batch/absolute/relative component placement, selected-component
    /// reads, per-component pad geometry (pins), connectivity-aware net airline lengths and
    /// placement verification (primitive-to-primitive clearance + advisory orientation).
    /// Coordinates are millimeters relative to the board origin; rotations in degrees CCW.
    /// The verification tools are the board-side counterpart of the read tools in Qa.cs.
    /// </summary>
    public static partial class AltiumHelper
    {
        private const int PlaneNetPadCount = 40;

        // ------------------------------------------------------------------ helpers

        /// <summary>Parses a JSON string array (or a comma/semicolon-separated list) into strings.</summary>
        internal static List<string> ParseStringList(string json)
        {
            var result = new List<string>();
            if (string.IsNullOrWhiteSpace(json)) return result;
            try
            {
                JArray arr = JArray.Parse(json);
                foreach (JToken t in arr)
                    if (t != null) result.Add(t.ToString());
                return result;
            }
            catch
            {
                foreach (string part in json.Split(',', ';'))
                {
                    string p = part.Trim().Trim('"', '\'');
                    if (p.Length > 0) result.Add(p);
                }
                return result;
            }
        }

        /// <summary>Resolves a target designator list from JSON, falling back to the current selection.</summary>
        private static List<string> ResolveTargets(string designatorsJson)
        {
            List<string> list = ParseStringList(designatorsJson);
            return list.Count > 0 ? list : SelectedComponentDesignators();
        }

        private static List<string> SelectedComponentDesignators()
        {
            var result = new List<string>();
            IPCB_Board board = GetCurrentBoard();
            if (board == null) return result;
            int count = 0;
            try { count = board.GetState_SelectecObjectCount(); } catch (Exception ex) { LogCatch("SelectedDesignators.Count", ex); }
            for (int i = 0; i < count; i++)
            {
                object o = null;
                try { o = board.Internal_GetState_SelectecObject(i); } catch (Exception ex) { LogCatch("SelectedDesignators.Get", ex); }
                if (o is IPCB_Component c)
                    result.Add(DesignatorOf(c));
            }
            return result;
        }

        private static string DesignatorOf(IPCB_Component comp)
        {
            try { return comp.GetState_Name().GetState_Text() ?? ""; }
            catch (Exception ex) { Catch.Log(ex); return ""; }
        }

        /// <summary>Iterates a component's own primitives (group iterator). Stops when action returns false.</summary>
        private static void ForEachCompPrimitive(IPCB_Component comp, string logName, Func<IPCB_Primitive, bool> action, params PCB.TObjectId[] ids)
        {
            object itObj = null;
            try
            {
                itObj = comp.Internal_GroupIterator_Create();
                if (itObj == null) return;
                var it = (IPCB_GroupIterator)itObj;
                it.SetState_FilterAll();
                it.AddFilter_ObjectSet(new SDKInterfaces::PCB.TObjectSet(ids));
                it.AddFilter_AllLayers();
                object primObj = it.Internal_FirstPCBObject();
                while (primObj != null)
                {
                    if (!action(primObj as IPCB_Primitive)) break;
                    primObj = it.Internal_NextPCBObject();
                }
            }
            catch (Exception ex) { LogCatch(logName, ex); }
            finally
            {
                if (itObj != null)
                {
                    try { comp.GroupIterator_Destroy(ref itObj); } catch (Exception ex) { Catch.Log(ex); }
                }
            }
        }

        private static List<IPCB_Pad> ComponentPads(IPCB_Component comp)
        {
            var pads = new List<IPCB_Pad>();
            ForEachCompPrimitive(comp, "ComponentPads", prim =>
            {
                if (prim is IPCB_Pad p) pads.Add(p);
                return true;
            }, PCB.TObjectId.ePadObject);
            return pads;
        }

        private static IPCB_Component FindOrNull(IPCB_Board board, string designator)
        {
            return string.IsNullOrWhiteSpace(designator) ? null : FindPcbComponent(board, designator);
        }

        /// <summary>Rotates a rotation-0 offset counterclockwise by the given degrees.</summary>
        private static (double X, double Y) RotateOffset(double dx, double dy, double degrees)
        {
            double rad = degrees * Math.PI / 180.0;
            double c = Math.Cos(rad), s = Math.Sin(rad);
            return (dx * c - dy * s, dx * s + dy * c);
        }

        /// <summary>Minimum-spanning-tree length over the given (x, y) points in mm (Prim's algorithm).</summary>
        private static double MstLengthMm(List<double[]> points)
        {
            int n = points.Count;
            if (n < 2) return 0.0;
            var inTree = new bool[n];
            var best = new double[n];
            for (int i = 1; i < n; i++) best[i] = double.MaxValue;
            double total = 0.0;
            for (int k = 0; k < n; k++)
            {
                int u = -1;
                for (int i = 0; i < n; i++)
                    if (!inTree[i] && (u < 0 || best[i] < best[u])) u = i;
                if (u < 0) break;
                inTree[u] = true;
                total += best[u];
                double ux = points[u][0], uy = points[u][1];
                for (int v = 0; v < n; v++)
                {
                    if (inTree[v]) continue;
                    double d = Math.Sqrt((ux - points[v][0]) * (ux - points[v][0]) + (uy - points[v][1]) * (uy - points[v][1]));
                    if (d < best[v]) best[v] = d;
                }
            }
            return total;
        }

        /// <summary>Moves a component to (x_mm, y_mm), optionally changing side first (layer top|bottom).</summary>
        private static void ApplyPlacement(IPCB_Board board, IPCB_Component comp, double x_mm, double y_mm, double rotation, string layer)
        {
            ModifyPcbPrimitive(comp, () =>
            {
            if (!string.IsNullOrWhiteSpace(layer))
            {
                int want = layer.Trim().Equals("bottom", StringComparison.OrdinalIgnoreCase)
                    ? (int)PCB.TV6_Layer.eV6_BottomLayer
                    : (int)PCB.TV6_Layer.eV6_TopLayer;
                int cur = 0;
                try { cur = comp.Internal_GetState_Layer(); } catch (Exception ex) { Catch.Log(ex); }
                if (cur != want)
                    IPCB_PrimitiveHelper.SetState_Layer(comp, (TV6_Layer)want);
            }
            comp.MoveToXY(MMsToCoord(x_mm), MMsToCoord(y_mm));
            if (rotation >= 0)
                comp.SetState_Rotation(rotation);
            });
            try { comp.Rebuild(); } catch (Exception ex) { Catch.Log(ex); }
            try { board.ViewManager_GraphicallyInvalidatePrimitive(comp); } catch (Exception ex) { Catch.Log(ex); }
        }

        // ------------------------------------------------------------------ placement tools

        /// <summary>
        /// Places any number of components at absolute positions in a single PCB transaction
        /// (one undo step). placementsJson = JSON array of {"designator", "x_mm", "y_mm",
        /// "rotation" (degrees, omit or -1 to keep), "layer" ("top"|"bottom", omit to keep)}.
        /// Changing side mirrors the footprint (position/rotation are applied after the flip,
        /// so the requested values stay authoritative). dry_run=true validates only.
        /// </summary>
        public static string PlaceComponents(string placementsJson, bool dry_run = false)
        {
            List<Dictionary<string, object>> items = null;
            try { items = JArray.Parse(placementsJson).Select(t => JsonUtil.ToDictionary(t)).ToList(); }
            catch { }
            if (items == null || items.Count == 0)
                return DesignJson.ToJson(new Dictionary<string, object>
                {
                    ["error"] = "placements must be a JSON array of {designator, x_mm, y_mm, rotation?, layer?}"
                });

            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            var resolved = new List<(string Des, double X, double Y, double Rot, string Layer)>();
            var missing = new List<string>();
            foreach (var it in items)
            {
                string des = (it.TryGetValue("designator", out object d) ? d?.ToString() : "").Trim();
                if (string.IsNullOrEmpty(des) || !it.ContainsKey("x_mm") || !it.ContainsKey("y_mm"))
                {
                    missing.Add(des ?? "<missing designator/x/y>");
                    continue;
                }
                if (FindOrNull(board, des) == null) { missing.Add(des); continue; }
                double x = Convert.ToDouble(DesignJson.Plain(it["x_mm"]), System.Globalization.CultureInfo.InvariantCulture);
                double y = Convert.ToDouble(DesignJson.Plain(it["y_mm"]), System.Globalization.CultureInfo.InvariantCulture);
                double rot = -1;
                if (it.TryGetValue("rotation", out object r) && r != null)
                    double.TryParse(r.ToString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out rot);
                string layer = it.TryGetValue("layer", out object l) ? l?.ToString() : null;
                resolved.Add((des, x, y, rot, layer));
            }

            if (dry_run)
                return DesignJson.ToJson(new Dictionary<string, object>
                {
                    ["dry_run"] = true,
                    ["planned"] = resolved.Count,
                    ["missing_designators"] = missing
                });

            return WithPcbEdit(board, () =>
            {
                var placed = new List<Dictionary<string, object>>();
                foreach (var r in resolved)
                {
                    IPCB_Component comp = FindPcbComponent(board, r.Des);
                    if (comp == null) { missing.Add(r.Des); continue; }
                    ApplyPlacement(board, comp, r.X, r.Y, r.Rot, r.Layer);
                    placed.Add(new Dictionary<string, object>
                    {
                        ["designator"] = r.Des,
                        ["x_mm"] = Math.Round(CoordToMMs(comp.GetState_XLocation()), 4),
                        ["y_mm"] = Math.Round(CoordToMMs(comp.GetState_YLocation()), 4),
                        ["rotation"] = Math.Round(comp.GetState_Rotation(), 2),
                        ["layer"] = LayerShortName((TV6_Layer)comp.Internal_GetState_Layer())
                    });
                }
                return DesignJson.ToJson(new Dictionary<string, object>
                {
                    ["placed_count"] = placed.Count,
                    ["components"] = placed,
                    ["missing_designators"] = missing
                });
            });
        }

        /// <summary>
        /// Sets one component's absolute position (and optionally rotation/side) on the PCB.
        /// rotation: degrees (omit or -1 to keep current). layer: "top"|"bottom" (omit to keep).
        /// Returns the final position as Altium reports it.
        /// </summary>
        public static string PcbSetComponentPosition(string designator, double x_mm, double y_mm, double rotation = -1, string layer = null)
        {
            if (string.IsNullOrWhiteSpace(designator)) return "Error: designator is required.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            IPCB_Component comp = FindPcbComponent(board, designator);
            if (comp == null) return "Error: component '" + designator + "' not found on the PCB.";
            return WithPcbEdit(board, () =>
            {
                ApplyPlacement(board, comp, x_mm, y_mm, rotation, layer);
                return DesignJson.ToJson(new Dictionary<string, object>
                {
                    ["designator"] = designator,
                    ["x_mm"] = Math.Round(CoordToMMs(comp.GetState_XLocation()), 4),
                    ["y_mm"] = Math.Round(CoordToMMs(comp.GetState_YLocation()), 4),
                    ["rotation"] = Math.Round(comp.GetState_Rotation(), 2),
                    ["layer"] = LayerShortName((TV6_Layer)comp.Internal_GetState_Layer())
                });
            });
        }

        /// <summary>
        /// Moves components by a RELATIVE offset from their current position (not absolute).
        /// dx_mm/dy_mm: signed offset in mm. rotation: if non-zero, sets a new absolute
        /// rotation (0 keeps the current rotation).
        /// </summary>
        public static string PcbMoveComponents(string designatorsJson, double dx_mm, double dy_mm, double rotation = 0)
        {
            List<string> designators = ParseStringList(designatorsJson);
            if (designators.Count == 0) return "Error: no designators provided.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            var missing = new List<string>();
            var moved = new List<Dictionary<string, object>>();
            var victims = new List<IPCB_Component>();
            foreach (string des in designators)
            {
                IPCB_Component comp = FindOrNull(board, des);
                if (comp == null) { missing.Add(des); continue; }
                victims.Add(comp);
            }

            return WithPcbEdit(board, () =>
            {
                foreach (IPCB_Component comp in victims)
                {
                    int nx = comp.GetState_XLocation() + MMsToCoord(dx_mm);
                    int ny = comp.GetState_YLocation() + MMsToCoord(dy_mm);
                    ModifyPcbPrimitive(comp, () =>
                    {
                        comp.MoveToXY(nx, ny);
                        if (rotation != 0)
                            comp.SetState_Rotation(rotation);
                    });
                    try { comp.Rebuild(); } catch (Exception ex) { Catch.Log(ex); }
                    try { board.ViewManager_GraphicallyInvalidatePrimitive(comp); } catch (Exception ex) { Catch.Log(ex); }
                    moved.Add(new Dictionary<string, object>
                    {
                        ["designator"] = DesignatorOf(comp),
                        ["x_mm"] = Math.Round(CoordToMMs(comp.GetState_XLocation()), 4),
                        ["y_mm"] = Math.Round(CoordToMMs(comp.GetState_YLocation()), 4),
                        ["rotation"] = Math.Round(comp.GetState_Rotation(), 2)
                    });
                }
                return DesignJson.ToJson(new Dictionary<string, object>
                {
                    ["moved_count"] = moved.Count,
                    ["components"] = moved,
                    ["missing_designators"] = missing
                });
            });
        }

        /// <summary>
        /// Reads the currently selected PCB components: designator, comment, footprint,
        /// layer, position (mm) and rotation. Returns an empty list when nothing is selected.
        /// </summary>
        public static List<Dictionary<string, object>> PcbGetSelectedComponents()
        {
            var result = new List<Dictionary<string, object>>();
            IPCB_Board board = GetCurrentBoard();
            if (board == null) return result;
            foreach (string des in SelectedComponentDesignators())
            {
                IPCB_Component comp = FindOrNull(board, des);
                if (comp == null) continue;
                result.Add(ComponentSnapshot(comp));
            }
            return result;
        }

        private static Dictionary<string, object> ComponentSnapshot(IPCB_Component comp)
        {
            var d = new Dictionary<string, object>
            {
                ["designator"] = DesignatorOf(comp),
                ["comment"] = SafeStr(() => comp.GetState_Comment().GetState_Text()),
                ["footprint"] = SafeStr(() => comp.GetState_Pattern()),
                ["layer"] = LayerShortName((TV6_Layer)comp.Internal_GetState_Layer()),
                ["x_mm"] = Math.Round(CoordToMMs(comp.GetState_XLocation()), 4),
                ["y_mm"] = Math.Round(CoordToMMs(comp.GetState_YLocation()), 4),
                ["rotation"] = Math.Round(comp.GetState_Rotation(), 2),
                ["description"] = SafeStr(() => comp.GetState_SourceDescription())
            };
            try { d["pads"] = ComponentPads(comp).Count; } catch (Exception ex) { Catch.Log(ex); }
            return d;
        }

        /// <summary>
        /// Pin geometry of the given components (or the current selection when the list is
        /// empty): per pad - name, net, absolute x/y (mm), dx/dy (pad offset from the component
        /// origin in the footprint's rotation-0 frame), rotation, layer, width/height/shape.
        /// To predict a pad position for a planned placement: mirror dx if placing on the
        /// bottom side, rotate (dx, dy) CCW by the planned rotation, then add the component origin.
        /// </summary>
        public static List<Dictionary<string, object>> PcbGetComponentPins(string designatorsJson = "")
        {
            var result = new List<Dictionary<string, object>>();
            List<string> designators = ParseStringList(designatorsJson);
            if (designators.Count == 0) designators = SelectedComponentDesignators();
            if (designators.Count == 0) return result;

            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null)
            {
                result.Add(new Dictionary<string, object> { ["error"] = err });
                return result;
            }

            foreach (string des in designators)
            {
                IPCB_Component comp = FindOrNull(board, des);
                if (comp == null)
                {
                    result.Add(new Dictionary<string, object> { ["designator"] = des, ["pins"] = new List<object>() });
                    continue;
                }
                result.Add(ComponentPins(board, comp));
            }
            return result;
        }

        private static Dictionary<string, object> ComponentPins(IPCB_Board board, IPCB_Component comp)
        {
            double compX = CoordToMMs(comp.GetState_XLocation());
            double compY = CoordToMMs(comp.GetState_YLocation());
            double rotDeg = comp.GetState_Rotation();
            bool bottom = comp.Internal_GetState_Layer() == (int)PCB.TV6_Layer.eV6_BottomLayer;
            double rad = rotDeg * Math.PI / 180.0;

            var d = new Dictionary<string, object>
            {
                ["designator"] = DesignatorOf(comp),
                ["x"] = Math.Round(compX, 4),
                ["y"] = Math.Round(compY, 4),
                ["rotation"] = Math.Round(rotDeg, 2),
                ["layer"] = LayerShortName((TV6_Layer)comp.Internal_GetState_Layer())
            };

            var pins = new List<Dictionary<string, object>>();
            foreach (IPCB_Pad pad in ComponentPads(comp))
            {
                double absDx = CoordToMMs(pad.GetState_XLocation()) - compX;
                double absDy = CoordToMMs(pad.GetState_YLocation()) - compY;
                if (bottom) absDx = -absDx;
                double dx = absDx * Math.Cos(rad) + absDy * Math.Sin(rad);
                double dy = -absDx * Math.Sin(rad) + absDy * Math.Cos(rad);

                var pin = new Dictionary<string, object>
                {
                    ["name"] = SafeStr(() => pad.GetState_Name()),
                    ["net"] = NetNameOf(pad),
                    ["x"] = Math.Round(CoordToMMs(pad.GetState_XLocation()), 4),
                    ["y"] = Math.Round(CoordToMMs(pad.GetState_YLocation()), 4),
                    ["dx"] = Math.Round(dx, 4),
                    ["dy"] = Math.Round(dy, 4),
                    ["rotation"] = Math.Round(pad.GetState_Rotation(), 2),
                    ["layer"] = LayerNameOf(pad)
                };
                AddPadSizes(pin, pad);
                pins.Add(pin);
            }
            d["pins"] = pins;
            return d;
        }

        private static void AddPadSizes(Dictionary<string, object> pin, IPCB_Pad pad)
        {
            try
            {
                pin["width_mm"] = Math.Round(CoordToMMs(pad.GetState_TopXSize()), 4);
                pin["height_mm"] = Math.Round(CoordToMMs(pad.GetState_TopYSize()), 4);
                int shape = pad.Internal_GetState_TopShape();
                pin["shape"] = Enum.IsDefined(typeof(PCB.TShape), shape) ? ((PCB.TShape)shape).ToString() : shape.ToString();
            }
            catch (Exception ex) { LogCatch("AddPadSizes", ex); }
        }

        /// <summary>
        /// Connectivity picture for the nets touching the given components (or the current
        /// selection): every pad board-wide on those nets (including pads of other components)
        /// plus the net's minimum-spanning-tree airline length in mm. Shorter airlines on
        /// critical nets mean a better placement. Large nets (planes, default &gt;40 pads)
        /// return only the target pads and skip the airline. Use to plan or score a placement.
        /// </summary>
        public static string PcbNetConnections(string designatorsJson = null, int maxPadsPerNet = 40)
        {
            List<string> targets = ParseStringList(designatorsJson);
            bool fromSelection = targets.Count == 0;
            if (fromSelection) targets = SelectedComponentDesignators();
            if (targets.Count == 0)
                return DesignJson.ToJson(new Dictionary<string, object>
                {
                    ["error"] = "No components to analyze (no designators given and no components selected)"
                });

            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            // Collect the nets touched by the target components.
            var netSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string des in targets)
            {
                IPCB_Component comp = FindOrNull(board, des);
                if (comp == null) continue;
                foreach (IPCB_Pad pad in ComponentPads(comp))
                {
                    string n = NetNameOf(pad);
                    if (!string.IsNullOrEmpty(n)) netSet.Add(n);
                }
            }
            if (netSet.Count == 0)
                return DesignJson.ToJson(new Dictionary<string, object>
                {
                    ["error"] = "Target components have no connected nets on the board"
                });

            // One board-wide pass: every pad on any of those nets.
            var padsByNet = new Dictionary<string, List<Dictionary<string, object>>>(StringComparer.OrdinalIgnoreCase);
            var netOrder = new List<string>();
            ForEachPcbObject(board, PCB.TObjectId.ePadObject, "PcbNetConnections.Pads", prim =>
            {
                var pad = prim as IPCB_Pad;
                if (pad == null) return true;
                string net = NetNameOf(pad);
                if (string.IsNullOrEmpty(net) || !netSet.Contains(net)) return true;
                if (!padsByNet.ContainsKey(net)) { padsByNet[net] = new List<Dictionary<string, object>>(); netOrder.Add(net); }
                padsByNet[net].Add(new Dictionary<string, object>
                {
                    ["designator"] = PadOwnerDesignator(pad),
                    ["pin"] = SafeStr(() => pad.GetState_Name()),
                    ["x"] = Math.Round(CoordToMMs(pad.GetState_XLocation()), 4),
                    ["y"] = Math.Round(CoordToMMs(pad.GetState_YLocation()), 4)
                });
                return true;
            });

            var nets = new List<Dictionary<string, object>>();
            foreach (string name in netOrder)
            {
                List<Dictionary<string, object>> pads = padsByNet[name];
                var entry = new Dictionary<string, object> { ["net"] = name, ["pad_count"] = pads.Count };
                if (pads.Count <= maxPadsPerNet)
                {
                    entry["airline_mst_mm"] = Math.Round(MstLengthMm(pads.Select(p => new[] { Convert.ToDouble(p["x"]), Convert.ToDouble(p["y"]) }).ToList()), 3);
                    entry["pads"] = pads;
                }
                else
                {
                    entry["airline_mst_mm"] = null;
                    entry["pads_truncated"] = true;
                    entry["pads"] = pads.Where(p => targets.Contains((string)p["designator"], StringComparer.OrdinalIgnoreCase)).ToList();
                }
                nets.Add(entry);
            }

            nets.Sort((a, b) =>
            {
                object am = a["airline_mst_mm"], bm = b["airline_mst_mm"];
                if (am == null && bm != null) return 1;
                if (am != null && bm == null) return -1;
                if (am == null) return string.Compare((string)a["net"], (string)b["net"], StringComparison.OrdinalIgnoreCase);
                return -((double)am).CompareTo((double)bm);
            });

            return DesignJson.ToJson(new Dictionary<string, object>
            {
                ["net_count"] = nets.Count,
                ["targets"] = targets,
                ["from_selection"] = fromSelection,
                ["nets"] = nets
            });
        }

        private static string PadOwnerDesignator(IPCB_Pad pad)
        {
            try
            {
                var c = IPCB_PrimitiveHelper.GetState_Component(pad);
                return c == null ? "" : DesignatorOf(c);
            }
            catch { return ""; }
        }

        /// <summary>
        /// Verifies a placement: checks each target component (or the selection) against every
        /// other component on the same side. Bounding boxes prefilter; close pairs are measured
        /// with true primitive-to-primitive distance (silkscreen text excluded). Reports
        /// bounding-box overlaps and pairs closer than clearance_mm. Run after placing.
        /// </summary>
        public static string PcbCheckPlacement(string designatorsJson = null, double clearance_mm = 0.15)
        {
            List<string> targets = ResolveTargets(designatorsJson);
            if (targets.Count == 0)
                return DesignJson.ToJson(new Dictionary<string, object>
                {
                    ["error"] = "No components to check (no designators given and no components selected)"
                });

            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            double clearance = Math.Max(0, clearance_mm);
            const double prefilterMarginMm = 0.65; // ~25 mil

            var comps = new List<IPCB_Component>();
            var rects = new Dictionary<IPCB_Component, CompRect>();
            ForEachComponent(board, "PcbCheckPlacement.Collect", comp =>
            {
                comps.Add(comp);
                CompRect r = ComponentRectMm(comp);
                if (r != null) rects[comp] = r;
                return true;
            });

            var missing = new List<string>();
            var violations = new List<Dictionary<string, object>>();
            int pairsChecked = 0;
            var processed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string des in targets)
            {
                IPCB_Component target = FindOrNull(board, des);
                if (target == null) { missing.Add(des); continue; }
                CompRect rectA = rects.TryGetValue(target, out CompRect ra) ? ra : null;
                int targetLayer = target.Internal_GetState_Layer();
                string targetDes = DesignatorOf(target);

                foreach (IPCB_Component other in comps)
                {
                    string otherDes = DesignatorOf(other);
                    if (string.IsNullOrEmpty(otherDes) || otherDes.Equals(targetDes, StringComparison.OrdinalIgnoreCase)) continue;
                    if (processed.Contains(otherDes)) continue;
                    if (other.Internal_GetState_Layer() != targetLayer) continue;

                    CompRect rectB = rects.TryGetValue(other, out CompRect rb) ? rb : null;
                    if (rectA == null || rectB == null) continue;

                    double overlapX = Math.Min(rectA.X2, rectB.X2) - Math.Max(rectA.X1, rectB.X1);
                    double overlapY = Math.Min(rectA.Y2, rectB.Y2) - Math.Max(rectA.Y1, rectB.Y1);
                    bool bboxOverlap = overlapX > 0 && overlapY > 0;
                    double separation = bboxOverlap ? 0 : Math.Max(-overlapX, -overlapY);

                    if (separation < clearance + prefilterMarginMm)
                    {
                        pairsChecked++;
                        double distMm = ComponentMinDistanceMm(board, target, other);
                        if (bboxOverlap || distMm < clearance)
                        {
                            var v = new Dictionary<string, object>
                            {
                                ["a"] = targetDes,
                                ["b"] = otherDes,
                                ["layer"] = LayerShortName((TV6_Layer)targetLayer),
                                ["type"] = bboxOverlap ? "bounding_box_overlap" : "clearance",
                                ["distance_mm"] = bboxOverlap ? 0 : Math.Round(distMm, 3)
                            };
                            if (bboxOverlap)
                            {
                                v["overlap_x_mm"] = Math.Round(Math.Max(0, overlapX), 3);
                                v["overlap_y_mm"] = Math.Round(Math.Max(0, overlapY), 3);
                            }
                            v["b_x"] = Math.Round(CoordToMMs(other.GetState_XLocation()), 3);
                            v["b_y"] = Math.Round(CoordToMMs(other.GetState_YLocation()), 3);
                            violations.Add(v);
                        }
                    }
                }
                processed.Add(targetDes);
            }

            return DesignJson.ToJson(new Dictionary<string, object>
            {
                ["checked_count"] = targets.Count,
                ["clearance_mm"] = clearance,
                ["close_pairs_measured"] = pairsChecked,
                ["violation_count"] = violations.Count,
                ["missing_designators"] = missing,
                ["violations"] = violations
            });
        }

        private static double ComponentMinDistanceMm(IPCB_Board board, IPCB_Component a, IPCB_Component b)
        {
            double minMm = double.MaxValue;
            bool any = false;
            bool touching = false;
            ForEachCompPrimitive(a, "PlaceCheck.A", pa =>
            {
                if (pa is IPCB_Text) return true;
                ForEachCompPrimitive(b, "PlaceCheck.B", pb =>
                {
                    if (pb is IPCB_Text) return true;
                    int d = 0;
                    try { d = board.PrimPrimDistance(pa, pb); } catch (Exception ex) { Catch.Log(ex); return true; }
                    any = true;
                    double mm = CoordToMMs(d);
                    if (mm < minMm) minMm = mm;
                    if (d <= 0) { touching = true; return false; }
                    return true;
                });
                return !touching;
            });
            return any ? minMm : double.MaxValue;
        }

        /// <summary>
        /// Advisory check: find 2-pad passives whose rotation could be improved. Each orthogonal
        /// rotation (0/90/180/270) is scored in place by summing, per pad: the net's airline (MST)
        /// length for routable nets, or the distance to the nearest same-net pad for plane nets.
        /// Reports a component when a different rotation beats the current one by at least
        /// min_improvement_mm. Geometry only - weigh suggestions with judgement (pull-ups and
        /// strapping resistors usually don't care; capacitor ground returns usually do).
        /// </summary>
        public static string PcbCheckOrientation(string designatorsJson = null, double min_improvement_mm = 0.5)
        {
            List<string> targets = ResolveTargets(designatorsJson);
            if (targets.Count == 0)
                return DesignJson.ToJson(new Dictionary<string, object>
                {
                    ["error"] = "No components to check (no designators given and no components selected)"
                });

            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            // net -> all pads (designator, x, y) board-wide
            var netPads = new Dictionary<string, List<double[]>>(StringComparer.OrdinalIgnoreCase);
            ForEachPcbObject(board, PCB.TObjectId.ePadObject, "Orientation.Pads", prim =>
            {
                var pad = prim as IPCB_Pad;
                if (pad == null) return true;
                string net = NetNameOf(pad);
                if (string.IsNullOrEmpty(net)) return true;
                if (!netPads.ContainsKey(net)) netPads[net] = new List<double[]>();
                netPads[net].Add(new[] { CoordToMMs(pad.GetState_XLocation()), CoordToMMs(pad.GetState_YLocation()) });
                return true;
            });

            var suggestions = new List<Dictionary<string, object>>();
            int checkedCount = 0;
            var missing = new List<string>();

            foreach (string des in targets)
            {
                IPCB_Component comp = FindOrNull(board, des);
                if (comp == null) { missing.Add(des); continue; }
                List<IPCB_Pad> pads = ComponentPads(comp);
                if (pads.Count != 2) continue;

                string name = DesignatorOf(comp);
                double compX = CoordToMMs(comp.GetState_XLocation());
                double compY = CoordToMMs(comp.GetState_YLocation());
                bool mirror = comp.Internal_GetState_Layer() == (int)PCB.TV6_Layer.eV6_BottomLayer;

                // Pad offsets in the rotation-0 frame (same math as component pins).
                double rad = comp.GetState_Rotation() * Math.PI / 180.0;
                var offsets = new List<(string Pin, string Net, double Dx, double Dy)>();
                bool skip = false;
                foreach (IPCB_Pad pad in pads)
                {
                    string net = NetNameOf(pad);
                    if (string.IsNullOrEmpty(net) || !netPads.ContainsKey(net)) { skip = true; break; }
                    double absDx = CoordToMMs(pad.GetState_XLocation()) - compX;
                    double absDy = CoordToMMs(pad.GetState_YLocation()) - compY;
                    if (mirror) absDx = -absDx;
                    double dx = absDx * Math.Cos(rad) + absDy * Math.Sin(rad);
                    double dy = -absDx * Math.Sin(rad) + absDy * Math.Cos(rad);
                    offsets.Add((SafeStr(() => pad.GetState_Name()), net, dx, dy));
                }
                if (skip) continue;

                checkedCount++;

                double? Score(double rotation, out List<Dictionary<string, object>> detail)
                {
                    detail = new List<Dictionary<string, object>>();
                    double total = 0.0;
                    foreach (var off in offsets)
                    {
                        double effDx = mirror ? -off.Dx : off.Dx;
                        var (ox, oy) = RotateOffset(effDx, off.Dy, rotation);
                        double px = compX + ox, py = compY + oy;

                        var cands = netPads[off.Net].Where(c => !(Math.Abs(c[0] - px) < 0.001 && Math.Abs(c[1] - py) < 0.001)).ToList();
                        if (cands.Count == 0) continue;
                        double value;
                        string metric;
                        if (cands.Count > PlaneNetPadCount)
                        {
                            value = double.MaxValue;
                            foreach (var c in cands)
                            {
                                double d = Math.Sqrt((px - c[0]) * (px - c[0]) + (py - c[1]) * (py - c[1]));
                                if (d < value) value = d;
                            }
                            metric = "nearest_return_mm";
                        }
                        else
                        {
                            var pts = new List<double[]>(cands);
                            pts.Add(new[] { px, py });
                            value = MstLengthMm(pts);
                            metric = "net_airline_mm";
                        }
                        total += value;
                        detail.Add(new Dictionary<string, object>
                        {
                            ["pin"] = off.Pin,
                            ["net"] = off.Net,
                            [metric] = Math.Round(value, 3)
                        });
                    }
                    if (detail.Count == 0) return null;
                    return total;
                }

                double current = comp.GetState_Rotation() % 360.0;
                double? curScore = Score(current, out _);
                if (curScore == null) continue;

                double bestRot = current, bestScore = curScore.Value;
                foreach (double r in new[] { 0d, 90d, 180d, 270d })
                {
                    double? s = Score(r, out _);
                    if (s != null && s.Value < bestScore) { bestScore = s.Value; bestRot = r; }
                }

                double improvement = curScore.Value - bestScore;
                if (Math.Abs(bestRot - current) > 0.01 && improvement >= min_improvement_mm)
                {
                    Score(bestRot, out List<Dictionary<string, object>> bestDetail);
                    suggestions.Add(new Dictionary<string, object>
                    {
                        ["designator"] = name,
                        ["current_rotation"] = Math.Round(current, 2),
                        ["suggested_rotation"] = bestRot,
                        ["improvement_mm"] = Math.Round(improvement, 3),
                        ["bbox_changes"] = Math.Abs((bestRot - current) % 180.0) > 0.01,
                        ["suggested_pads"] = bestDetail
                    });
                }
            }

            suggestions.Sort((a, b) => -Convert.ToDouble(a["improvement_mm"]).CompareTo(Convert.ToDouble(b["improvement_mm"])));
            return DesignJson.ToJson(new Dictionary<string, object>
            {
                ["checked_count"] = checkedCount,
                ["min_improvement_mm"] = min_improvement_mm,
                ["suggestion_count"] = suggestions.Count,
                ["missing_designators"] = missing,
                ["suggestions"] = suggestions
            });
        }
    }
}
