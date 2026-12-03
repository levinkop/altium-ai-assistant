extern alias SDKInterfaces;
using System;
using System.IO;
using System.Reflection;
using DXP;
using PCB;

namespace AI.Assistant
{
    /// <summary>
    /// Public facade over the Altium.SDK services used by MCP tools and the SdkInvoker.
    /// Split into partial files by domain: Project, Documents, Pcb, Schematic, Ui.
    /// Every public static method with simple parameters is auto-registered as an MCP tool
    /// by <see cref="SdkToolGenerator"/>.
    /// </summary>
    public static partial class AltiumHelper
    {
        // ------------------------------------------------------------------ version-neutral SDK access
        // PCB.GlobalVars / SCH.GlobalVars / EDP.Utils live in version-specific assemblies
        // (Altium.SDK.dll in older versions, Altium.Edp.Classes.dll in AD21+). They are resolved at
        // runtime via reflection so the plugin stays compatible with every Altium version.

        private static Type FindSdkType(string fullName)
        {
            try
            {
                Type t = Type.GetType(fullName, false);
                if (t != null) return t;
            }
            catch (Exception ex) { Catch.Log(ex); }

            try
            {
                foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    try
                    {
                        Type t = asm.GetType(fullName, false);
                        if (t != null) return t;
                    }
                    catch (Exception ex) { Catch.Log(ex); }
                }
            }
            catch (Exception ex) { Catch.Log(ex); }
            return null;
        }

        private static object GetSdkStaticProperty(string typeName, string propertyName)
        {
            Type t = FindSdkType(typeName);
            if (t == null) throw new InvalidOperationException("SDK type not found: " + typeName);
            PropertyInfo p = t.GetProperty(propertyName, BindingFlags.Public | BindingFlags.Static);
            if (p == null) throw new InvalidOperationException("SDK property not found: " + typeName + "." + propertyName);
            return p.GetValue(null, null);
        }

        private static object InvokeSdkStatic(string typeName, string methodName, params object[] args)
        {
            Type t = FindSdkType(typeName);
            if (t == null) throw new InvalidOperationException("SDK type not found: " + typeName);
            MethodInfo m = t.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static);
            if (m == null) throw new InvalidOperationException("SDK method not found: " + typeName + "." + methodName);
            return m.Invoke(null, args);
        }

        internal static object GetPcbServerObject()
        {
            return GetSdkStaticProperty("PCB.GlobalVars", "PCBServer");
        }

        internal static object GetSchServerObject()
        {
            return GetSdkStaticProperty("SCH.GlobalVars", "SchServer");
        }

        internal static double CoordToMMs(int coord)
        {
            return Convert.ToDouble(InvokeSdkStatic("EDP.Utils", "CoordToMMs", coord));
        }

        internal static int MMsToCoord(double mm)
        {
            return Convert.ToInt32(InvokeSdkStatic("EDP.Utils", "MMsToCoord", mm));
        }

        /// <summary>True when the PCB server is currently running in Altium Designer.</summary>
        public static bool IsPcbServerRunning
        {
            get
            {
                try { return GetPcbServerObject() != null; }
                catch { return false; }
            }
        }

        /// <summary>True when the schematic server is currently running in Altium Designer.</summary>
        public static bool IsSchServerRunning
        {
            get
            {
                try { return GetSchServerObject() != null; }
                catch { return false; }
            }
        }

        /// <summary>Starts the PCB server (required before any PCB access).</summary>
        public static void StartPcbServer()
        {
            if (!IsPcbServerRunning)
                DXP.GlobalVars.Client.StartServer("PCB");
        }

        /// <summary>Starts the schematic server (required before any SCH access).</summary>
        public static void StartSchServer()
        {
            if (!IsSchServerRunning)
                DXP.GlobalVars.Client.StartServer("SCH");
        }

        /// <summary>Returns the currently focused PCB board or null.</summary>
        public static IPCB_Board GetCurrentBoard()
        {
            StartPcbServer();
            var pcbSrv = GetPcbServerObject();
            if (pcbSrv == null) return null;
            return ((PCB.IPCB_ServerInterface)pcbSrv).Internal_GetCurrentPCBBoard() as PCB.IPCB_Board;
        }

        /// <summary>Returns the currently focused project or null.</summary>
        public static IDXPProject GetCurrentProject()
        {
            try
            {
                var ws = DXP.GlobalVars.DXPWorkSpace as DXP.IDXPWorkSpace;
                if (ws == null) return null;
                IDXPProject focused = DXP.IDXPWorkSpaceHelper.DM_FocusedProject(ws);

                // Altium reports the "Free Documents" pseudo-project as the focused project
                // when the user/agent never explicitly focused a real project in the Projects
                // panel (e.g. right after create_project opened a new .PrjPcb). Treat it as
                // "no project" and fall back to the real project that owns the focused
                // document (or the first real project if there is exactly one).
                if (focused != null)
                {
                    string file = "";
                    try { file = focused.DM_ProjectFileName() ?? ""; } catch (Exception ex) { Catch.Log(ex); }
                    bool isFreeDocs = string.IsNullOrWhiteSpace(file) ||
                        string.Equals(file.Trim(), "Free Documents", StringComparison.OrdinalIgnoreCase);
                    if (!isFreeDocs)
                        return focused;
                }

                int n = 0;
                try { n = ws.DM_ProjectCount(); } catch (Exception ex) { Catch.Log(ex); }
                IDXPProject docProject = null;
                IDXPProject single = null;
                int realCount = 0;
                for (int i = 0; i < n; i++)
                {
                    IDXPProject prj = null;
                    try { prj = DXP.IDXPWorkSpaceHelper.DM_Projects(ws, i); } catch (Exception ex) { Catch.Log(ex); }
                    if (prj == null) continue;
                    string prjFile = "";
                    try { prjFile = prj.DM_ProjectFileName() ?? ""; } catch (Exception ex) { Catch.Log(ex); }
                    if (string.IsNullOrWhiteSpace(prjFile) ||
                        string.Equals(prjFile.Trim(), "Free Documents", StringComparison.OrdinalIgnoreCase))
                        continue; // skip the pseudo-project itself
                    single = prj;
                    realCount++;
                    if (docProject == null && ProjectOwnsFocusedDocument(ws, prj))
                        docProject = prj;
                }

                if (docProject != null) return docProject;
                if (single != null && realCount == 1) return single;
                // No real project: keep the Free Documents pseudo-project so document
                // listing still works for standalone open documents.
                return focused;
            }
            catch (Exception ex)
            {
                LogCatch("GetCurrentProject", ex);
                return null;
            }
        }

        private static bool ProjectOwnsFocusedDocument(DXP.IDXPWorkSpace ws, DXP.IDXPProject prj)
        {
            try
            {
                DXP.IDXPDocument focus = DXP.IDXPWorkSpaceHelper.DM_FocusedDocument(ws);
                if (focus == null) return false;
                string focusPath = "";
                try { focusPath = focus.DM_FullPath() ?? ""; } catch (Exception ex) { Catch.Log(ex); }
                if (string.IsNullOrEmpty(focusPath)) return false;

                int count = prj.DM_LogicalDocumentCount();
                for (int i = 0; i < count; i++)
                {
                    DXP.IDXPDocument doc = null;
                    try { doc = prj.Internal_DM_LogicalDocuments(i) as DXP.IDXPDocument; } catch (Exception ex) { Catch.Log(ex); }
                    if (doc == null) continue;
                    string docPath = "";
                    try { docPath = doc.DM_FullPath() ?? ""; } catch (Exception ex) { Catch.Log(ex); }
                    if (string.Equals(docPath, focusPath, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            catch (Exception ex) { LogCatch("ProjectOwnsFocusedDocument", ex); }
            return false;
        }

        /// <summary>Logs an SDK failure with the calling operation name; never throws.</summary>
        internal static void LogCatch(string context, Exception ex)
        {
            ServerLog.Write("SDK", context + ": " + (ex == null ? "unknown error" : ex.Message));
        }

        /// <summary>Maps a document extension to the Altium document kind used to open it.</summary>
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

        /// <summary>
        /// Creates a filtered board iterator over the given object set with all layers enabled.
        /// Callers are responsible for calling <see cref="DestroyBoardIterator"/> in a finally block.
        /// </summary>
        internal static IPCB_BoardIterator CreateBoardIterator(IPCB_Board board, params PCB.TObjectId[] objectIds)
        {
            object itObj = board.BoardIterator_Create();
            if (itObj == null) return null;
            IPCB_BoardIterator it = (IPCB_BoardIterator)itObj;
            it.AddFilter_ObjectSet(new SDKInterfaces::PCB.TObjectSet(objectIds));
            it.AddFilter_AllLayers();
            it.AddFilter_Method((int)PCB.TIterationMethod.eProcessAll);
            return it;
        }

        /// <summary>Destroys a board iterator, releasing the underlying SDK resource.</summary>
        internal static void DestroyBoardIterator(IPCB_Board board, IPCB_BoardIterator it)
        {
            if (it == null) return;
            try { board.BoardIterator_Destroy(ref it); } catch (Exception ex) { Catch.Log(ex); }
        }
    }
}
