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
                string name = Path.GetFileName(documentPath);
                if (!File.Exists(documentPath))
                    return "Error: file not found: " + documentPath;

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
                    try { srvDoc = DXP.GlobalVars.Client.OpenDocument(kind, documentPath); } catch (Exception ex) { Catch.Log(ex); }
                }
                if (srvDoc == null)
                    return "Error: Altium failed to open '" + name + "'";
                try { DXP.GlobalVars.Client.ShowDocument(srvDoc); } catch (Exception ex) { Catch.Log(ex); }
                try { srvDoc.Focus(); } catch (Exception ex) { Catch.Log(ex); }
                return "Opened document: " + name;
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
