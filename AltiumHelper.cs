using System;
using System.Collections.Generic;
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
            result.Add(info);
            return result;
        }

        private static int CountComponents(IPCB_Board board)
        {
            int count = 0;
            try
            {
                object itObj = board.BoardIterator_Create();
                if (itObj == null) return 0;
                IPCB_BoardIterator it = (IPCB_BoardIterator)itObj;
                it.AddFilter_ObjectSet(new PCB.TObjectSet(PCB.TObjectId.eComponentObject));
                it.SetState_FilterAll();
                IPCB_Component comp = it.FirstPCBObject() as IPCB_Component;
                while (comp != null)
                {
                    count++;
                    comp = it.NextPCBObject() as IPCB_Component;
                }
                board.BoardIterator_Destroy(ref it);
            }
            catch { }
            return count;
        }

        public static List<Dictionary<string, object>> ListComponents()
        {
            var result = new List<Dictionary<string, object>>();
            IPCB_Board board = GetCurrentBoard();
            if (board == null) return result;

            try
            {
                object itObj = board.BoardIterator_Create();
                if (itObj == null) return result;
                IPCB_BoardIterator it = (IPCB_BoardIterator)itObj;
                it.AddFilter_ObjectSet(new PCB.TObjectSet(PCB.TObjectId.eComponentObject));
                it.SetState_FilterAll();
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
                board.BoardIterator_Destroy(ref it);
            }
            catch { }
            return result;
        }

        public static List<Dictionary<string, object>> ListNets()
        {
            var result = new List<Dictionary<string, object>>();
            IPCB_Board board = GetCurrentBoard();
            if (board == null) return result;

            try
            {
                object itObj = board.BoardIterator_Create();
                if (itObj == null) return result;
                IPCB_BoardIterator it = (IPCB_BoardIterator)itObj;
                it.AddFilter_ObjectSet(new PCB.TObjectSet(PCB.TObjectId.eNetObject));
                it.SetState_FilterAll();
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
                board.BoardIterator_Destroy(ref it);
            }
            catch { }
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
                if (board == null) return "No PCB document open";

                object itObj = board.BoardIterator_Create();
                if (itObj == null) return "Cannot create iterator";
                IPCB_BoardIterator it = (IPCB_BoardIterator)itObj;
                it.AddFilter_ObjectSet(new PCB.TObjectSet(PCB.TObjectId.eComponentObject));
                it.SetState_FilterAll();

                int selected = 0;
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
                board.BoardIterator_Destroy(ref it);
                return $"Selected {selected} components";
            }
            catch (Exception ex)
            {
                return $"Error: {ex.Message}";
            }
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
    }
}
