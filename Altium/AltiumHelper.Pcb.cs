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
                ["ComponentCount"] = CountComponents(board)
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

            IPCB_BoardIterator it = null;
            try
            {
                it = CreateBoardIterator(board, PCB.TObjectId.eComponentObject);
                if (it == null) return result;
                IPCB_Component comp = it.FirstPCBObject() as IPCB_Component;
                while (comp != null)
                {
                    string des = "";
                    string comment = "";
                    try { des = comp.GetState_Name().GetState_Text(); } catch { }
                    try { comment = comp.GetState_Comment().GetState_Text(); } catch { }

                    var dict = new Dictionary<string, object>
                    {
                        ["Designator"] = des,
                        ["Comment"] = comment,
                        ["Layer"] = ((TV6_Layer)comp.Internal_GetState_Layer()).ToString(),
                        ["X"] = Utils.CoordToMMs(comp.GetState_XLocation()),
                        ["Y"] = Utils.CoordToMMs(comp.GetState_YLocation()),
                        ["Rotation"] = comp.GetState_Rotation(),
                        ["Description"] = comp.GetState_SourceDescription() ?? ""
                    };
                    result.Add(dict);
                    comp = it.NextPCBObject() as IPCB_Component;
                }
            }
            catch { }
            finally { DestroyBoardIterator(board, it); }
            return result;
        }

        /// <summary>Lists all net names on the current PCB.</summary>
        public static List<Dictionary<string, object>> ListNets()
        {
            var result = new List<Dictionary<string, object>>();
            IPCB_Board board = GetCurrentBoard();
            if (board == null) return result;

            IPCB_BoardIterator it = null;
            try
            {
                it = CreateBoardIterator(board, PCB.TObjectId.eNetObject);
                if (it == null) return result;
                IPCB_Net net = it.FirstPCBObject() as IPCB_Net;
                while (net != null)
                {
                    var dict = new Dictionary<string, object>
                    {
                        ["Name"] = net.GetState_Name() ?? ""
                    };
                    result.Add(dict);
                    net = it.NextPCBObject() as IPCB_Net;
                }
            }
            catch { }
            finally { DestroyBoardIterator(board, it); }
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
            catch { }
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
                IPCB_Board board = GetCurrentBoard();
                if (board == null)
                {
                    string openResult = OpenPcbDocument();
                    if (openResult.StartsWith("Error", StringComparison.OrdinalIgnoreCase) ||
                        openResult.StartsWith("No PCB", StringComparison.OrdinalIgnoreCase))
                        return "No PCB document open. " + openResult;
                    board = GetCurrentBoard();
                    if (board == null)
                        return "No PCB document open. Tried to open the project PCB document: " + openResult;
                }

                IPCB_BoardIterator it = CreateBoardIterator(board, PCB.TObjectId.eComponentObject);
                if (it == null) return "Cannot create iterator";

                int selected = 0;
                try
                {
                    IPCB_Component comp = it.FirstPCBObject() as IPCB_Component;
                    while (comp != null)
                    {
                        string des = "";
                        string comment = "";
                        try { des = comp.GetState_Name().GetState_Text(); } catch { }
                        try { comment = comp.GetState_Comment().GetState_Text(); } catch { }

                        bool match = string.IsNullOrEmpty(query) ||
                                     (des.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) ||
                                     (comment.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
                        if (match)
                        {
                            comp.SetState_Selected(true);
                            selected++;
                        }
                        comp = it.NextPCBObject() as IPCB_Component;
                    }
                }
                finally { DestroyBoardIterator(board, it); }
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

                IPCB_Board board = GetCurrentBoard();
                if (board == null)
                {
                    string openResult = OpenPcbDocument();
                    if (openResult.StartsWith("Error", StringComparison.OrdinalIgnoreCase) ||
                        openResult.StartsWith("No PCB", StringComparison.OrdinalIgnoreCase))
                        return "No PCB document open. " + openResult;
                    board = GetCurrentBoard();
                    if (board == null)
                        return "No PCB document open. Tried to open the project PCB document: " + openResult;
                }

                IPCB_Component target = FindPcbComponent(board, designator);
                if (target == null)
                    return "Component '" + designator + "' not found on the PCB board";

                FocusPcbBoard(board);

                try { RunOnView("PCB:DeSelect", ""); } catch { }
                try { target.SetState_Selected(true); } catch { }
                try { board.ViewManager_GraphicallyInvalidatePrimitive(target); } catch { }
                try { board.Update_PCBGraphicalView(false, true); } catch { }

                ZoomToPcbComponent(board, target);

                try { RunOnView("PCB:RunQuery", "Apply=True|Expr=IsSelected|Mask=True|Select=True"); } catch { }
                try { RunOnView("PCB:Zoom", "Action=Redraw"); } catch { }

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
            catch { }

            IPCB_BoardIterator it = null;
            try
            {
                it = CreateBoardIterator(board, PCB.TObjectId.eComponentObject);
                if (it == null) return null;
                IPCB_Component comp = it.FirstPCBObject() as IPCB_Component;
                while (comp != null)
                {
                    string des = "";
                    try { des = comp.GetState_Name().GetState_Text(); } catch { }
                    if (!string.IsNullOrEmpty(des) && des.Equals(designator, StringComparison.OrdinalIgnoreCase))
                        return comp;
                    comp = it.NextPCBObject() as IPCB_Component;
                }
            }
            catch { }
            finally { DestroyBoardIterator(board, it); }
            return null;
        }

        private static int CountComponents(IPCB_Board board)
        {
            int count = 0;
            IPCB_BoardIterator it = null;
            try
            {
                it = CreateBoardIterator(board, PCB.TObjectId.eComponentObject);
                if (it == null) return 0;
                IPCB_Component comp = it.FirstPCBObject() as IPCB_Component;
                while (comp != null)
                {
                    count++;
                    comp = it.NextPCBObject() as IPCB_Component;
                }
            }
            catch { }
            finally { DestroyBoardIterator(board, it); }
            return count;
        }

        private static IPCB_BoardOutline GetBoardOutline(IPCB_Board board)
        {
            try
            {
                IPCB_BoardOutline outline = board.Internal_GetState_BoardOutline() as IPCB_BoardOutline;
                if (outline != null) return outline;
            }
            catch { }

            IPCB_BoardIterator it = null;
            try
            {
                it = CreateBoardIterator(board, PCB.TObjectId.eBoardOutlineObject);
                if (it == null) return null;
                return it.FirstPCBObject() as IPCB_BoardOutline;
            }
            catch { return null; }
            finally { DestroyBoardIterator(board, it); }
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
                catch { }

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
                    catch { }
                }

                if (!any)
                {
                    info["BoardSize_note"] = "board outline has no readable geometry";
                    return;
                }

                double widthMm = Math.Round(Utils.CoordToMMs((int)Math.Abs(maxX - minX)), 3);
                double heightMm = Math.Round(Utils.CoordToMMs((int)Math.Abs(maxY - minY)), 3);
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
            catch { }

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
                catch { }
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
                catch { }
            }

            if (haveRect)
            {
                try
                {
                    board.GraphicalView_ZoomOnRect(x1 - Margin, y1 - Margin, x2 + Margin, y2 + Margin);
                    board.GraphicalView_ZoomRedraw();
                }
                catch { }
            }
        }
    }
}
