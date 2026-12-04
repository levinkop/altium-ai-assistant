using System;
using System.Collections.Generic;
using DXP;
using PCB;

namespace AI.Assistant
{
    public static partial class AltiumHelper
    {
        /// <summary>Full path of the focused project file (or "(no project)").</summary>
        public static string GetCurrentProjectName()
        {
            IDXPProject prj = GetCurrentProject();
            return prj?.DM_ProjectFullPath() ?? "(no project)";
        }

        /// <summary>Full path of the focused document (or "(no document)").</summary>
        public static string GetCurrentDocumentName()
        {
            try
            {
                IDXPDocument doc = DXP.IDXPWorkSpaceHelper.DM_FocusedDocument((DXP.IDXPWorkSpace)DXP.GlobalVars.DXPWorkSpace);
                return doc?.DM_FullPath() ?? "(no document)";
            }
            catch (Exception ex) { LogCatch("GetCurrentDocumentName", ex); return "(no document)"; }
        }

        /// <summary>Full path of the first PCB document in the current project, or null.</summary>
        public static string GetProjectPcbDocumentPath()
        {
            try
            {
                IDXPProject prj = GetCurrentProject();
                if (prj == null) return null;
                int docCount = prj.DM_LogicalDocumentCount();
                for (int i = 0; i < docCount; i++)
                {
                    IDXPDocument doc = prj.Internal_DM_LogicalDocuments(i) as IDXPDocument;
                    if (doc == null) continue;
                    if (doc.DM_DocumentKind().Equals("PCB", StringComparison.OrdinalIgnoreCase))
                    {
                        string full = doc.DM_FullPath();
                        if (!string.IsNullOrEmpty(full))
                            return full;
                    }
                }
            }
            catch (Exception ex) { LogCatch("GetProjectPcbDocumentPath", ex); }
            return null;
        }

        /// <summary>Lists all logical documents of the current project (name, full path, kind, open state).</summary>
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
                    IDXPDocument doc = prj.Internal_DM_LogicalDocuments(i) as IDXPDocument;
                    if (doc == null) continue;
                    var dict = new Dictionary<string, object>
                    {
                        ["Name"] = doc.DM_FileName() ?? "",
                        ["FullPath"] = doc.DM_FullPath() ?? "",
                        ["Kind"] = doc.DM_DocumentKind() ?? "",
                        ["IsOpen"] = doc.DM_DocumentIsLoaded(),
                        ["ExistsOnDisk"] = System.IO.File.Exists(doc.DM_FullPath() ?? "")
                    };
                    result.Add(dict);
                }
            }
            catch (Exception ex) { LogCatch("GetProjectDocuments", ex); }
            return result;
        }

        /// <summary>Counts schematic sheets in the current project.</summary>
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
                    IDXPDocument doc = prj.Internal_DM_LogicalDocuments(i) as IDXPDocument;
                    if (doc == null) continue;
                    string kind = doc.DM_DocumentKind();
                    if (kind.Equals("SCH", StringComparison.OrdinalIgnoreCase))
                        sheets++;
                }
                return sheets;
            }
            catch (Exception ex) { LogCatch("GetSchematicSheetCount", ex); return 0; }
        }

        /// <summary>
        /// Builds a project-level summary: project name, document counts,
        /// schematic/PCB totals and server states.
        /// </summary>
        public static Dictionary<string, object> GetProjectSummary()
        {
            var info = new Dictionary<string, object>();
            try
            {
                IDXPProject prj = GetCurrentProject();
                if (prj != null)
                {
                    info["ProjectName"] = prj.DM_ProjectFileName() ?? "(no project)";
                    info["ProjectPath"] = prj.DM_ProjectFullPath() ?? "";
                    info["ProjectDirectory"] = System.IO.Path.GetDirectoryName(prj.DM_ProjectFullPath() ?? "") ?? "";
                    int docCount = prj.DM_LogicalDocumentCount();
                    info["DocumentCount"] = docCount;

                    int schCount = 0, pcbCount = 0;
                    for (int i = 0; i < docCount; i++)
                    {
                        IDXPDocument doc = prj.Internal_DM_LogicalDocuments(i) as IDXPDocument;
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
            }
            catch (Exception ex) { LogCatch("GetProjectSummary", ex); }
            return info;
        }
    }
}
