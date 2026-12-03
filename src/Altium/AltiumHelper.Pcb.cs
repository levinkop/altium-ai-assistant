using System;
using System.Collections.Generic;
using EDP;
using PCB;

namespace AI.Assistant
{
    public static partial class AltiumHelper
    {
        /// <summary>
        /// Returns information about the current PCB board: file name, component count
        /// and physical dimensions in mm / mils.
        /// </summary>
        public static List<Dictionary<string, object>> GetBoardInfo()
        {
            var result = new List<Dictionary<string, object>>();
            IPCB_Board board = GetCurrentBoard();
            if (board == null) return result;

            var info = new Dictionary<string, object>
            {
                ["BoardName"] = board.GetState_FileName() ?? "Untitled",
                ["ComponentCount"] = CountComponents(board),
                ["OriginX_mm"] = CoordToMMs(board.GetState_XOrigin()),
                ["OriginY_mm"] = CoordToMMs(board.GetState_YOrigin())
            };

            AddBoardDimensions(info, board);

            result.Add(info);
            return result;
        }

        /// <summary>Lists all PCB components: designator, comment, X/Y (mm), layer, rotation, description.</summary>
        public static List<Dictionary<string, object>> ListComponents()
        {
            var result = new List<Dictionary<string, object>>();
            IPCB_Board board = GetCurrentBoard();
            if (board == null) return result;

            ForEachComponent(board, "ListComponents", comp =>
            {
                string des = "";
                string comment = "";
                try { des = comp.GetState_Name().GetState_Text(); } catch (Exception ex) { Catch.Log(ex); }
                try { comment = comp.GetState_Comment().GetState_Text(); } catch (Exception ex) { Catch.Log(ex); }

                var dict = new Dictionary<string, object>
                {
                    ["Designator"] = des,
                    ["Comment"] = comment,
                    ["Layer"] = ((TV6_Layer)comp.Internal_GetState_Layer()).ToString(),
                    ["X"] = CoordToMMs(comp.GetState_XLocation()),
                    ["Y"] = CoordToMMs(comp.GetState_YLocation()),
                    ["Rotation"] = comp.GetState_Rotation(),
                    ["Description"] = comp.GetState_SourceDescription() ?? ""
                };
                result.Add(dict);
                return true;
            });
            return result;
        }

        /// <summary>Lists all net names on the current PCB.</summary>
        public static List<Dictionary<string, object>> ListNets()
        {
            var result = new List<Dictionary<string, object>>();
            IPCB_Board board = GetCurrentBoard();
            if (board == null) return result;

            ForEachPcbObject(board, PCB.TObjectId.eNetObject, "ListNets", prim =>
            {
                var net = prim as IPCB_Net;
                if (net != null)
                    result.Add(new Dictionary<string, object> { ["Name"] = net.GetState_Name() ?? "" });
                return true;
            });
            return result;
        }

        /// <summary>Lists all layer names of the current PCB layer stack.</summary>
        public static List<Dictionary<string, object>> ListLayers()
        {
            var result = new List<Dictionary<string, object>>();
            IPCB_Board board = GetCurrentBoard();
            if (board == null) return result;

            try
            {
                object stackObj = board.GetState_LayerStack();
                if (stackObj == null) return result;
                IPCB_LayerStack stack = (IPCB_LayerStack)stackObj;

                for (int i = 0; i < 100; i++)
                {
                    IPCB_LayerObject layer = null;
                    try { layer = (IPCB_LayerObject)stack.LayerObject((TV6_Layer)i); } catch { break; }
                    if (layer == null) break;
                    var dict = new Dictionary<string, object>
                    {
                        ["Name"] = layer.GetState_LayerName() ?? ""
                    };
                    result.Add(dict);
                }
            }
            catch (Exception ex) { LogCatch("ListLayers", ex); }
            return result;
        }

        /// <summary>
        /// Selects PCB components whose designator or comment matches a substring filter.
        /// An empty filter selects everything.
        /// </summary>
        public static string SelectComponents(string query)
        {
            try
            {
                IPCB_Board board = GetBoardOrOpen(out string err);
                if (board == null)
                    return err;

                int selected = 0;
                ForEachComponent(board, "SelectComponents", comp =>
                {
                    string des = "";
                    string comment = "";
                    try { des = comp.GetState_Name().GetState_Text(); } catch (Exception ex) { Catch.Log(ex); }
                    try { comment = comp.GetState_Comment().GetState_Text(); } catch (Exception ex) { Catch.Log(ex); }

                    bool match = string.IsNullOrEmpty(query) ||
                                 (des.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) ||
                                 (comment.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (match)
                    {
                        comp.SetState_Selected(true);
                        selected++;
                    }
                    return true;
                });
                return "Selected " + selected + " components";
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        /// <summary>Clears all selection on the PCB.</summary>
        public static string ClearSelection()
        {
            try
            {
                DXP.Utils.RunCommand("PCB:DeSelect", "");
                return "Selection cleared";
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        /// <summary>Zooms to fit the whole PCB board.</summary>
        public static string ZoomToBoard()
        {
            try
            {
                DXP.Utils.RunCommand("PCB:Zoom", "Action=Board");
                return "Zoomed to board";
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        /// <summary>
        /// Finds a component by designator on the PCB board, selects it and zooms to it.
        /// Opens the project PCB document automatically when none is open.
        /// </summary>
        public static string ShowPcbComponent(string designator)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(designator))
                    return "Designator is empty";

                IPCB_Board board = GetBoardOrOpen(out string err);
                if (board == null)
                    return err;

                IPCB_Component target = FindPcbComponent(board, designator);
                if (target == null)
                    return "Component '" + designator + "' not found on the PCB board";

                FocusPcbBoard(board);

                try { RunOnView("PCB:DeSelect", ""); } catch (Exception ex) { Catch.Log(ex); }
                try { target.SetState_Selected(true); } catch (Exception ex) { Catch.Log(ex); }
                try { board.ViewManager_GraphicallyInvalidatePrimitive(target); } catch (Exception ex) { Catch.Log(ex); }
                try { board.Update_PCBGraphicalView(false, true); } catch (Exception ex) { Catch.Log(ex); }

                ZoomToPcbComponent(board, target);

                try { RunOnView("PCB:RunQuery", "Apply=True|Expr=IsSelected|Mask=True|Select=True"); } catch (Exception ex) { Catch.Log(ex); }
                try { RunOnView("PCB:Zoom", "Action=Redraw"); } catch (Exception ex) { Catch.Log(ex); }

                return "Found '" + designator + "' on the PCB; component selected and zoomed.";
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        private static IPCB_Component FindPcbComponent(IPCB_Board board, string designator)
        {
            try
            {
                object byRef = board.Internal_GetPcbComponentByRefDes(designator);
                if (byRef is IPCB_Component found) return found;
            }
            catch (Exception ex) { Catch.Log(ex); }

            IPCB_Component result = null;
            ForEachComponent(board, "FindPcbComponent", comp =>
            {
                string des = "";
                try { des = comp.GetState_Name().GetState_Text(); } catch (Exception ex) { Catch.Log(ex); }
                if (!string.IsNullOrEmpty(des) && des.Equals(designator, StringComparison.OrdinalIgnoreCase))
                {
                    result = comp;
                    return false;
                }
                return true;
            });
            return result;
        }

        private static int CountComponents(IPCB_Board board)
        {
            int count = 0;
            ForEachComponent(board, "CountComponents", comp => { count++; return true; });
            return count;
        }

        private static IPCB_BoardOutline GetBoardOutline(IPCB_Board board)
        {
            try
            {
                IPCB_BoardOutline outline = board.Internal_GetState_BoardOutline() as IPCB_BoardOutline;
                if (outline != null) return outline;
            }
            catch (Exception ex) { LogCatch("GetBoardOutline.FastPath", ex); }

            IPCB_BoardOutline result = null;
            ForEachPcbObject(board, PCB.TObjectId.eBoardOutlineObject, "GetBoardOutline.Iterator", prim =>
            {
                var outline = prim as IPCB_BoardOutline;
                if (outline != null)
                {
                    result = outline;
                    return false;
                }
                return true;
            });
            return result;
        }

        /// <summary>
        /// Returns the current PCB board, opening the project's PCB document when none is
        /// open. On failure returns null and sets error with a user-facing message.
        /// </summary>
        private static IPCB_Board GetBoardOrOpen(out string error)
        {
            error = null;
            IPCB_Board board = GetCurrentBoard();
            if (board != null)
            {
                var project = GetCurrentProject();
                string path = board.GetState_FileName();
                if (project != null && !string.IsNullOrWhiteSpace(project.DM_ProjectFullPath()) &&
                    (string.IsNullOrWhiteSpace(path) || project.Internal_DM_GetDocumentFromPath(path) == null))
                {
                    error = "The current PCB does not belong to the selected project. Open the intended project PCB first.";
                    return null;
                }
                return board;
            }

            string openResult = OpenPcbDocument();
            if (ToolResult.From(openResult).IsError ||
                openResult.StartsWith("No PCB", StringComparison.OrdinalIgnoreCase))
            {
                error = "No PCB document open. " + openResult;
                return null;
            }

            board = GetCurrentBoard();
            if (board == null)
                error = "No PCB document open. Tried to open the project PCB document: " + openResult;
            return board;
        }

        /// <summary>
        /// Iterates PCB objects of the given type on the board. The action returns false to
        /// stop iteration early. Failures are logged and swallowed (matches sibling readers).
        /// </summary>
        private static void ForEachPcbObject(IPCB_Board board, PCB.TObjectId objectId, string logName, Func<IPCB_Primitive, bool> action)
        {
            IPCB_BoardIterator it = null;
            try
            {
                it = CreateBoardIterator(board, objectId);
                if (it == null) return;
                object prim = it.FirstPCBObject();
                while (prim != null)
                {
                    if (!action(prim as IPCB_Primitive)) break;
                    prim = it.NextPCBObject();
                }
            }
            catch (Exception ex) { LogCatch(logName, ex); }
            finally { DestroyBoardIterator(board, it); }
        }

        /// <summary>Iterates all components on the board; see <see cref="ForEachPcbObject"/>.</summary>
        private static void ForEachComponent(IPCB_Board board, string logName, Func<IPCB_Component, bool> action)
        {
            ForEachPcbObject(board, PCB.TObjectId.eComponentObject, logName, prim => action(prim as IPCB_Component));
        }

        private static void AddBoardDimensions(Dictionary<string, object> info, IPCB_Board board)
        {
            try
            {
                IPCB_BoardOutline outline = GetBoardOutline(board);
                if (outline == null)
                {
                    info["BoardSize_note"] = "board outline not available";
                    return;
                }

                long minX = long.MaxValue, minY = long.MaxValue, maxX = long.MinValue, maxY = long.MinValue;
                bool any = false;

                try
                {
                    PCB.ICoordRect bbox = outline.Internal_BoundingRectangle();
                    if (bbox == null)
                        bbox = outline.Internal_xBoundingRectangle();
                    if (bbox != null)
                    {
                        minX = bbox.GetX1();
                        minY = bbox.GetY1();
                        maxX = bbox.GetX2();
                        maxY = bbox.GetY2();
                        any = true;
                    }
                }
                catch (Exception ex) { LogCatch("AddBoardDimensions.BBox", ex); }

                if (!any)
                {
                    try
                    {
                        int pointCount = outline.GetState_PointCount();
                        for (int i = 0; i < pointCount; i++)
                        {
                            PCB.IPolySegment seg = outline.Internal_GetState_Segments(i);
                            if (seg == null) continue;
                            long x = seg.GetVx();
                            long y = seg.GetVy();
                            if (x < minX) minX = x;
                            if (y < minY) minY = y;
                            if (x > maxX) maxX = x;
                            if (y > maxY) maxY = y;
                            any = true;
                        }
                    }
                    catch (Exception ex) { LogCatch("AddBoardDimensions.Segments", ex); }
                }

                if (!any)
                {
                    info["BoardSize_note"] = "board outline has no readable geometry";
                    return;
                }

                double widthMm = Math.Round(CoordToMMs((int)Math.Abs(maxX - minX)), 3);
                double heightMm = Math.Round(CoordToMMs((int)Math.Abs(maxY - minY)), 3);
                double widthMils = Math.Round(widthMm * 39.37007874, 2);
                double heightMils = Math.Round(heightMm * 39.37007874, 2);

                info["BoardWidth_mm"] = widthMm;
                info["BoardHeight_mm"] = heightMm;
                info["BoardWidth_mils"] = widthMils;
                info["BoardHeight_mils"] = heightMils;
                info["BoardSize_mm"] = widthMm + " x " + heightMm;
                info["BoardSize_mils"] = widthMils + " x " + heightMils;
            }
            catch (Exception ex)
            {
                info["BoardSize_note"] = "error reading outline: " + ex.Message;
            }
        }

        private static void ZoomToPcbComponent(IPCB_Board board, IPCB_Component target)
        {
            const int Margin = 500000;
            int x1 = 0, y1 = 0, x2 = 0, y2 = 0;
            bool haveRect = false;

            try
            {
                PCB.CoordRect cr = PCB.IPCB_ComponentHelper.BoundingRectangleNoNameComment(target);
                if (cr != null)
                {
                    x1 = cr.X1; y1 = cr.Y1; x2 = cr.X2; y2 = cr.Y2;
                    haveRect = true;
                }
            }
            catch (Exception ex) { LogCatch("ZoomToPcbComponent.BBoxHelper", ex); }

            if (!haveRect)
            {
                try
                {
                    PCB.ICoordRect bbox = target.Internal_BoundingRectangleNoNameComment();
                    if (bbox != null)
                    {
                        x1 = bbox.GetX1(); y1 = bbox.GetY1(); x2 = bbox.GetX2(); y2 = bbox.GetY2();
                        haveRect = true;
                    }
                }
                catch (Exception ex) { LogCatch("ZoomToPcbComponent.BBox", ex); }
            }

            if (!haveRect)
            {
                try
                {
                    int x = target.GetState_XLocation();
                    int y = target.GetState_YLocation();
                    x1 = x - Margin; y1 = y - Margin; x2 = x + Margin; y2 = y + Margin;
                    haveRect = true;
                }
                catch (Exception ex) { LogCatch("ZoomToPcbComponent.Coords", ex); }
            }

            if (haveRect)
            {
                try
                {
                    board.GraphicalView_ZoomOnRect(x1 - Margin, y1 - Margin, x2 + Margin, y2 + Margin);
                    board.GraphicalView_ZoomRedraw();
                }
                catch (Exception ex) { LogCatch("ZoomToPcbComponent.Zoom", ex); }
            }
        }
    }
}
