using System;
using System.IO;
using DXP;
using PCB;
using RT_ClientServerInterface;

namespace AI.Assistant
{
    public static partial class AltiumHelper
    {
        /// <summary>
        /// Opens any document by full path and brings it to the front.
        /// The Altium document kind is auto-detected from the file extension.
        /// </summary>
        public static string OpenDocument(string documentPath)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(documentPath))
                    return "Error: document path is empty";
                if (!Path.IsPathRooted(documentPath))
                    documentPath = Path.GetFullPath(Path.Combine(DefaultCreateDir(), documentPath));
                else documentPath = Path.GetFullPath(documentPath);
                string name = Path.GetFileName(documentPath);

                // A freshly created document (create_pcb_document / create_schematic_sheet)
                // is already open in Altium even when the disk file is not yet written (e.g.
                // saved into an unsaved "Free Documents" workspace). Prefer the open document
                // and only fall back to opening from disk when it is not open yet. Without
                // this, OpenDocument fails with "file not found" for a board that IS open and
                // the agent loops on pcb_update_from_schematic forever.
                string kind = GetDocumentKind(documentPath);
                RT_ClientServerInterface.IServerDocument srvDoc = null;
                try
                {
                    if (DXP.GlobalVars.Client.IsDocumentOpen(documentPath))
                        srvDoc = DXP.GlobalVars.Client.GetDocumentByPath(documentPath);
                }
                catch (Exception ex) { Catch.Log(ex); }
                if (srvDoc == null)
                {
                    if (!File.Exists(documentPath))
                        return "Error: file not found: " + documentPath;
                    try { srvDoc = DXP.GlobalVars.Client.OpenDocument(kind, documentPath); } catch (Exception ex) { Catch.Log(ex); }
                }
                if (srvDoc == null)
                    return "Error: Altium failed to open '" + name + "'";
                DXP.GlobalVars.Client.ShowDocument(srvDoc);
                srvDoc.Focus();
                var focused = DXP.GlobalVars.DXPWorkSpace.DM_FocusedDocument();
                if (focused == null || !string.Equals(Path.GetFullPath(focused.DM_FullPath()), documentPath, StringComparison.OrdinalIgnoreCase))
                    return "Error: opened document but could not verify focus: " + documentPath;
                return "Opened document: " + documentPath;
            }
            catch (Exception ex)
            {
                return "Error: " + ex.Message;
            }
        }

        /// <summary>
        /// Finds the first PCB document of the current project and opens it.
        /// Call before PCB operations when no board is open.
        /// </summary>
        public static string OpenPcbDocument()
        {
            try
            {
                // The board may already be the current board even when the disk file
                // is missing (e.g. a freshly created PcbDoc in the Free Documents
                // workspace). In that case just focus it - do NOT fail on "file not found".
                IPCB_Board board = GetCurrentBoard();
                if (board != null)
                {
                    FocusPcbBoard(board);
                    string file = "";
                    try { file = board.GetState_FileName() ?? ""; } catch (Exception ex) { Catch.Log(ex); }
                    return string.IsNullOrWhiteSpace(file)
                        ? "PCB board is already the current document."
                        : "Opened PCB document: " + file;
                }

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

        /// <summary>Brings the PCB document backing the given board to the front.</summary>
        internal static void FocusPcbBoard(IPCB_Board board)
        {
            string path = "";
            try { path = board.GetState_FileName(); } catch (Exception ex) { Catch.Log(ex); }
            if (string.IsNullOrEmpty(path)) return;

            object srvDocObj = null;
            try
            {
                if (DXP.GlobalVars.Client.IsDocumentOpen(path))
                    srvDocObj = DXP.GlobalVars.Client.GetDocumentByPath(path);
            }
            catch (Exception ex) { Catch.Log(ex); }
            RT_ClientServerInterface.IServerDocument srvDoc = srvDocObj as RT_ClientServerInterface.IServerDocument;
            if (srvDoc == null)
            {
                try { srvDoc = DXP.GlobalVars.Client.OpenDocument("PCB", path); } catch (Exception ex) { Catch.Log(ex); }
            }
            if (srvDoc != null)
            {
                try { DXP.GlobalVars.Client.ShowDocument(srvDoc); } catch (Exception ex) { Catch.Log(ex); }
                try { srvDoc.Focus(); } catch (Exception ex) { Catch.Log(ex); }
            }
        }
    }
}
