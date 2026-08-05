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
        // (Altium.SDK.dll in AD17, Altium.Edp.Classes.dll in AD21+). They are resolved at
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
                return ws == null ? null : DXP.IDXPWorkSpaceHelper.DM_FocusedProject(ws);
            }
            catch (Exception ex)
            {
                LogCatch("GetCurrentProject", ex);
                return null;
            }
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
