using System;
using System.Collections.Generic;
using System.IO;
using DXP;
using PCB;
using SCH;
using EDP;

namespace AI.Assistant
{
    public static class AltiumHelper
    {
        public static bool IsPcbServerRunning
        {
            get
            {
                try { return PCB.GlobalVars.PCBServer != null; }
                catch { return false; }
            }
        }

        public static bool IsSchServerRunning
        {
            get
            {
                try { return SCH.GlobalVars.SchServer != null; }
                catch { return false; }
            }
        }

        public static void StartPcbServer()
        {
            if (!IsPcbServerRunning)
                DXP.GlobalVars.Client.StartServer("PCB");
        }

        public static void StartSchServer()
        {
            if (!IsSchServerRunning)
                DXP.GlobalVars.Client.StartServer("SCH");
        }

        public static IPCB_Board GetCurrentBoard()
        {
            StartPcbServer();
            var pcbSrv = PCB.GlobalVars.PCBServer;
            if (pcbSrv == null) return null;
            return pcbSrv.GetCurrentPCBBoard();
        }

        public static IDXPProject GetCurrentProject()
        {
            try
            {
                return DXP.GlobalVars.DXPWorkSpace.DM_FocusedProject();
            }
            catch { return null; }
        }

        public static string GetCurrentProjectName()
        {
            IDXPProject prj = GetCurrentProject();
            return prj?.DM_ProjectFileName() ?? "(no project)";
        }

        public static string GetCurrentDocumentName()
        {
            try
            {
                IDXPDocument doc = DXP.GlobalVars.DXPWorkSpace.DM_FocusedDocument();
                return doc?.DM_FileName() ?? "(no document)";
            }
            catch { return "(no document)"; }
        }

        public static string GetProjectPcbDocumentPath()
        {
            try
            {
                IDXPProject prj = GetCurrentProject();
                if (prj == null) return null;
                int docCount = prj.DM_LogicalDocumentCount();
                for (int i = 0; i < docCount; i++)
                {
                    IDXPDocument doc = prj.DM_LogicalDocuments(i);
                    if (doc == null) continue;
                    if (doc.DM_DocumentKind().Equals("PCB", StringComparison.OrdinalIgnoreCase))
                    {
                        string full = doc.DM_FullPath();
                        if (!string.IsNullOrEmpty(full))
                            return full;
                    }
                }
            }
            catch { }
            return null;
        }

        public static string OpenDocument(string documentPath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(documentPath))
                    return "Error: document path is empty";
                string name = Path.GetFileName(documentPath);
                if (!File.Exists(documentPath))
                    return "Error: file not found: " + documentPath;

                string kind = GetDocumentKind(documentPath);
                object srvDoc = null;
                try
                {
                    if (DXP.GlobalVars.Client.IsDocumentOpen(documentPath))
                        srvDoc = DXP.GlobalVars.Client.Internal_GetDocumentByPath(documentPath);
                }
                catch { }
                if (srvDoc == null)
                {
                    try { srvDoc = DXP.GlobalVars.Client.Internal_OpenDocument(kind, documentPath); } catch { }
                }
                if (srvDoc == null)
                    return "Error: Altium failed to open '" + name + "'";
                try { DXP.GlobalVars.Client.ShowDocument(srvDoc); } catch { }
                try { ((DXP.IServerDocument)srvDoc).Focus(); } catch { }
                return "Opened document: " + name;
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        public static string OpenPcbDocument()
        {
            try
            {
                string path = GetProjectPcbDocumentPath();
                if (path == null)
                    return "No PCB document found in the current project";
                return OpenDocument(path);
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        private static string GetDocumentKind(string path)
        {
            string ext = Path.GetExtension(path);
            if (string.IsNullOrEmpty(ext)) return "PCB";
            switch (ext.ToLowerInvariant())
            {
                case ".pcbdoc": return "PCB";
                case ".schdoc": return "SCH";
                case ".schlib": return "SCHLIB";
                case ".pcblib": return "PCBLIB";
                default: return "PCB";
            }
        }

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

        private static IPCB_BoardIterator CreateBoardIterator(IPCB_Board board, params PCB.TObjectId[] objectIds)
        {
            object itObj = board.BoardIterator_Create();
            if (itObj == null) return null;
            IPCB_BoardIterator it = (IPCB_BoardIterator)itObj;
            it.AddFilter_ObjectSet(new PCB.TObjectSet(objectIds));
            it.AddFilter_AllLayers();
            it.AddFilter_Method((int)PCB.TIterationMethod.eProcessAll);
            return it;
        }

        private static void DestroyBoardIterator(IPCB_Board board, IPCB_BoardIterator it)
        {
            if (it == null) return;
            try { board.BoardIterator_Destroy(ref it); } catch { }
        }

        private static DXP.IServerDocumentView GetCurrentView()
        {
            try { return DXP.GlobalVars.Client.Internal_GetCurrentView() as DXP.IServerDocumentView; }
            catch { return null; }
        }

        private static void RunOnView(string cmdId, string cmdParams)
        {
            DXP.IServerDocumentView view = GetCurrentView();
            if (view != null)
                DXP.Utils.RunCommand(cmdId, cmdParams, view);
            else
                DXP.Utils.RunCommand(cmdId, cmdParams);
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

                double widthMm = Math.Round(EDP.Utils.CoordToMMs((int)Math.Abs(maxX - minX)), 3);
                double heightMm = Math.Round(EDP.Utils.CoordToMMs((int)Math.Abs(maxY - minY)), 3);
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
                        ["X"] = EDP.Utils.CoordToMMs(comp.GetState_XLocation()),
                        ["Y"] = EDP.Utils.CoordToMMs(comp.GetState_YLocation()),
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
                    try { layer = (IPCB_LayerObject)stack.LayerObject((PCB.TV6_Layer)i); } catch { break; }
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

        public static List<Dictionary<string, object>> ListSchematicComponents()
        {
            var result = new List<Dictionary<string, object>>();
            try
            {
                StartSchServer();
                IDXPProject prj = GetCurrentProject();
                if (prj == null) return result;

                int docCount = prj.DM_LogicalDocumentCount();
                for (int i = 0; i < docCount; i++)
                {
                    IDXPDocument doc = prj.DM_LogicalDocuments(i);
                    if (doc == null) continue;
                    string kind = doc.DM_DocumentKind();
                    if (!kind.Equals("SCH", StringComparison.OrdinalIgnoreCase))
                        continue;

                    ISch_Document schDoc = SCH.GlobalVars.SchServer.LoadSchDocumentByPath(doc.DM_FullPath());
                    if (schDoc == null) continue;

                    object itObj = schDoc.SchIterator_Create();
                    if (itObj == null) continue;
                    SCH.ISch_Iterator it = (SCH.ISch_Iterator)itObj;
                    it.AddFilter_ObjectSet(new SCH.TObjectSet(SCH.TObjectId.eSchComponent));

                    ISch_Component comp = it.FirstSchObject() as ISch_Component;
                    while (comp != null)
                    {
                        var dict = new Dictionary<string, object>
                        {
                            ["Designator"] = comp.GetState_SchDesignator()?.GetState_Text() ?? "",
                            ["Comment"] = "",
                            ["LibReference"] = comp.GetState_DesignItemId() ?? "",
                            ["Description"] = "",
                            ["Document"] = doc.DM_FileName() ?? ""
                        };
                        result.Add(dict);
                        comp = it.NextSchObject() as ISch_Component;
                    }
                    schDoc.SchIterator_Destroy(ref it);
                }
            }
            catch { }
            return result;
        }

        public static string ShowSchematicComponent(string designator)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(designator))
                    return "Designator is empty";

                StartSchServer();
                IDXPProject prj = GetCurrentProject();
                if (prj == null) return "No project open";

                int docCount = prj.DM_LogicalDocumentCount();
                for (int i = 0; i < docCount; i++)
                {
                    IDXPDocument doc = prj.DM_LogicalDocuments(i);
                    if (doc == null) continue;
                    if (!doc.DM_DocumentKind().Equals("SCH", StringComparison.OrdinalIgnoreCase))
                        continue;

                    ISch_Document schDoc = SCH.GlobalVars.SchServer.LoadSchDocumentByPath(doc.DM_FullPath());
                    if (schDoc == null) continue;

                    object itObj = schDoc.SchIterator_Create();
                    if (itObj == null) continue;
                    SCH.ISch_Iterator it = (SCH.ISch_Iterator)itObj;
                    it.AddFilter_ObjectSet(new SCH.TObjectSet(SCH.TObjectId.eSchComponent));

                    ISch_Component comp = it.FirstSchObject() as ISch_Component;
                    while (comp != null)
                    {
                        string des = "";
                        try { des = comp.GetState_SchDesignator()?.GetState_Text(); } catch { }

                        if (!string.IsNullOrEmpty(des) && des.Equals(designator, StringComparison.OrdinalIgnoreCase))
                        {
                            ShowAndSelectComponent(schDoc, comp, doc.DM_FullPath());
                            schDoc.SchIterator_Destroy(ref it);
                            return $"Found '{des}' on {doc.DM_FileName()}; document opened and component highlighted.";
                        }
                        comp = it.NextSchObject() as ISch_Component;
                    }
                    schDoc.SchIterator_Destroy(ref it);
                }
                return $"Component '{designator}' not found in project schematic sheets";
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        private static void ShowAndSelectComponent(ISch_Document schDoc, ISch_Component comp, string fullPath)
        {
            object srvDoc = null;
            try
            {
                if (DXP.GlobalVars.Client.IsDocumentOpen(fullPath))
                    srvDoc = DXP.GlobalVars.Client.Internal_GetDocumentByPath(fullPath);
            }
            catch { }
            if (srvDoc == null)
            {
                try { srvDoc = DXP.GlobalVars.Client.Internal_OpenDocument("SCH", fullPath); } catch { }
            }
            if (srvDoc != null)
            {
                try { DXP.GlobalVars.Client.ShowDocument(srvDoc); } catch { }
                try { ((DXP.IServerDocument)srvDoc).Focus(); } catch { }
            }

            try
            {
                object itObj = schDoc.SchIterator_Create();
                if (itObj != null)
                {
                    SCH.ISch_Iterator it = (SCH.ISch_Iterator)itObj;
                    it.SetState_FilterAll();
                    SCH.ISch_GraphicalObject go = it.FirstSchObject() as SCH.ISch_GraphicalObject;
                    while (go != null)
                    {
                        try { go.SetState_Selection(false); } catch { }
                        go = it.NextSchObject() as SCH.ISch_GraphicalObject;
                    }
                    schDoc.SchIterator_Destroy(ref it);
                }
            }
            catch { }

            try { comp.SetState_Selection(true); } catch { }

            object subItObj = null;
            try { subItObj = comp.SchIterator_Create(); } catch { }
            if (subItObj != null)
            {
                try
                {
                    SCH.ISch_Iterator subIt = (SCH.ISch_Iterator)subItObj;
                    subIt.SetState_FilterAll();
                    SCH.ISch_GraphicalObject go = subIt.FirstSchObject() as SCH.ISch_GraphicalObject;
                    while (go != null)
                    {
                        try { go.SetState_Selection(true); } catch { }
                        go = subIt.NextSchObject() as SCH.ISch_GraphicalObject;
                    }
                    comp.SchIterator_Destroy(ref subIt);
                }
                catch { }
            }

            try { schDoc.GraphicallyInvalidate(); } catch { }
            try { schDoc.UpdateDisplayForCurrentSheet(); } catch { }

            try
            {
                SCH.ICoordRect bbox = null;
                try { bbox = schDoc.Internal_BoundingRectangle_Selected(); } catch { }
                if (bbox == null)
                {
                    try
                    {
                        SCH.ISch_GraphicalObject go = comp as SCH.ISch_GraphicalObject;
                        if (go != null) bbox = go.Internal_BoundingRectangle();
                    }
                    catch { }
                }
                if (bbox != null && srvDoc is DXP.IServerDocument)
                {
                    object viewObj = null;
                    try { viewObj = ((DXP.IServerDocument)srvDoc).Internal_GetView(0); } catch { }
                    if (viewObj is SCH.ISDFGraphicalView gv)
                    {
                        var rect = new DXP.Rect();
                        const int Margin = 200;
                        rect.Left = bbox.GetLeft() - Margin;
                        rect.Top = bbox.GetTop() - Margin;
                        rect.Right = bbox.GetRight() + Margin;
                        rect.Bottom = bbox.GetBottom() + Margin;
                        gv.ZoomToRect(rect, true, null);
                    }
                }
            }
            catch { }

            try { RunOnView("Sch:FilterSelect", "Apply=True|Expr=IsSelected|Zoom=True|Mask=False"); } catch { }
        }

        public static string RunCommand(string cmdId, string cmdParams = "")
        {
            try
            {
                DXP.Utils.RunCommand(cmdId, cmdParams);
                return $"Command '{cmdId}' executed successfully";
            }
            catch (Exception ex)
            {
                return $"Error executing command '{cmdId}': {ex.Message}";
            }
        }

        public static string ShowMessage(string text, string caption = "AI Assistant")
        {
            try
            {
                DXP.Utils.ShowInfo(text, caption);
                return "OK";
            }
            catch (Exception ex)
            {
                return $"Error: {ex.Message}";
            }
        }

        public static List<Dictionary<string, object>> GetProjectDocuments()
        {
            var result = new List<Dictionary<string, object>>();
            try
            {
                IDXPProject prj = GetCurrentProject();
                if (prj == null) return result;

                int docCount = prj.DM_LogicalDocumentCount();
                for (int i = 0; i < docCount; i++)
                {
                    IDXPDocument doc = prj.DM_LogicalDocuments(i);
                    if (doc == null) continue;
                    var dict = new Dictionary<string, object>
                    {
                        ["Name"] = doc.DM_FileName() ?? "",
                        ["FullPath"] = doc.DM_FullPath() ?? "",
                        ["Kind"] = doc.DM_DocumentKind() ?? "",
                        ["IsOpen"] = doc.DM_DocumentIsLoaded()
                    };
                    result.Add(dict);
                }
            }
            catch { }
            return result;
        }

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
                return $"Selected {selected} components";
            }
            catch (Exception ex)
            {
                return $"Error: {ex.Message}";
            }
        }

        public static int GetSchematicSheetCount()
        {
            try
            {
                IDXPProject prj = GetCurrentProject();
                if (prj == null) return 0;
                int docCount = prj.DM_LogicalDocumentCount();
                int sheets = 0;
                for (int i = 0; i < docCount; i++)
                {
                    IDXPDocument doc = prj.DM_LogicalDocuments(i);
                    if (doc == null) continue;
                    string kind = doc.DM_DocumentKind();
                    if (kind.Equals("SCH", StringComparison.OrdinalIgnoreCase))
                        sheets++;
                }
                return sheets;
            }
            catch { return 0; }
        }

        public static int GetSchComponentCount()
        {
            int total = 0;
            try
            {
                StartSchServer();
                IDXPProject prj = GetCurrentProject();
                if (prj == null) return 0;

                int docCount = prj.DM_LogicalDocumentCount();
                for (int i = 0; i < docCount; i++)
                {
                    IDXPDocument doc = prj.DM_LogicalDocuments(i);
                    if (doc == null) continue;
                    string kind = doc.DM_DocumentKind();
                    if (!kind.Equals("SCH", StringComparison.OrdinalIgnoreCase))
                        continue;

                    ISch_Document schDoc = SCH.GlobalVars.SchServer.LoadSchDocumentByPath(doc.DM_FullPath());
                    if (schDoc == null) continue;

                    object itObj = schDoc.SchIterator_Create();
                    if (itObj == null) continue;
                    SCH.ISch_Iterator it = (SCH.ISch_Iterator)itObj;
                    it.AddFilter_ObjectSet(new SCH.TObjectSet(SCH.TObjectId.eSchComponent));

                    ISch_Component comp = it.FirstSchObject() as ISch_Component;
                    while (comp != null)
                    {
                        total++;
                        comp = it.NextSchObject() as ISch_Component;
                    }
                    schDoc.SchIterator_Destroy(ref it);
                }
            }
            catch { }
            return total;
        }

        public static Dictionary<string, object> GetProjectSummary()
        {
            var info = new Dictionary<string, object>();
            try
            {
                IDXPProject prj = GetCurrentProject();
                if (prj != null)
                {
                    info["ProjectName"] = prj.DM_ProjectFileName() ?? "(no project)";
                    int docCount = prj.DM_LogicalDocumentCount();
                    info["DocumentCount"] = docCount;

                    int schCount = 0, pcbCount = 0;
                    for (int i = 0; i < docCount; i++)
                    {
                        IDXPDocument doc = prj.DM_LogicalDocuments(i);
                        if (doc == null) continue;
                        string kind = doc.DM_DocumentKind();
                        if (kind.Equals("SCH", StringComparison.OrdinalIgnoreCase)) schCount++;
                        else if (kind.Equals("PCB", StringComparison.OrdinalIgnoreCase)) pcbCount++;
                    }
                    info["SchematicSheets"] = schCount;
                    info["PCBDocuments"] = pcbCount;
                }
                else
                {
                    info["ProjectName"] = "(no project)";
                }

                info["PCBServerRunning"] = IsPcbServerRunning;
                info["SchServerRunning"] = IsSchServerRunning;

                if (IsPcbServerRunning)
                {
                    IPCB_Board board = GetCurrentBoard();
                    if (board != null)
                    {
                        info["ActiveBoard"] = board.GetState_FileName() ?? "Untitled";
                        info["PCBComponentCount"] = CountComponents(board);
                    }
                }

                if (IsSchServerRunning)
                {
                    info["SCHComponentCount"] = GetSchComponentCount();
                }
            }
            catch { }
            return info;
        }

        public static string ClearSelection()
        {
            try
            {
                DXP.Utils.RunCommand("PCB:DeSelect", "");
                return "Selection cleared";
            }
            catch (Exception ex)
            {
                return $"Error: {ex.Message}";
            }
        }

        public static string ZoomToBoard()
        {
            try
            {
                DXP.Utils.RunCommand("PCB:Zoom", "Action=Board");
                return "Zoomed to board";
            }
            catch (Exception ex)
            {
                return $"Error: {ex.Message}";
            }
        }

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
                    return $"Component '{designator}' not found on the PCB board";

                FocusPcbBoard(board);

                try { RunOnView("PCB:DeSelect", ""); } catch { }
                try { target.SetState_Selected(true); } catch { }
                try { board.ViewManager_GraphicallyInvalidatePrimitive(target); } catch { }
                try { board.Update_PCBGraphicalView(false, true); } catch { }

                ZoomToPcbComponent(board, target);

                try { RunOnView("PCB:RunQuery", "Apply=True|Expr=IsSelected|Mask=True|Select=True"); } catch { }
                try { RunOnView("PCB:Zoom", "Action=Redraw"); } catch { }

                return $"Found '{designator}' on the PCB; component selected and zoomed.";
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

        private static void FocusPcbBoard(IPCB_Board board)
        {
            string path = "";
            try { path = board.GetState_FileName(); } catch { }
            if (string.IsNullOrEmpty(path)) return;

            object srvDoc = null;
            try
            {
                if (DXP.GlobalVars.Client.IsDocumentOpen(path))
                    srvDoc = DXP.GlobalVars.Client.Internal_GetDocumentByPath(path);
            }
            catch { }
            if (srvDoc == null)
            {
                try { srvDoc = DXP.GlobalVars.Client.Internal_OpenDocument("PCB", path); } catch { }
            }
            if (srvDoc != null)
            {
                try { DXP.GlobalVars.Client.ShowDocument(srvDoc); } catch { }
                try { ((DXP.IServerDocument)srvDoc).Focus(); } catch { }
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
