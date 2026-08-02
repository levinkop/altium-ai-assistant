using System;
using System.IO;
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
        /// <summary>True when the PCB server is currently running in Altium Designer.</summary>
        public static bool IsPcbServerRunning
        {
            get
            {
                try { return PCB.GlobalVars.PCBServer != null; }
                catch { return false; }
            }
        }

        /// <summary>True when the schematic server is currently running in Altium Designer.</summary>
        public static bool IsSchServerRunning
        {
            get
            {
                try { return SCH.GlobalVars.SchServer != null; }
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
            var pcbSrv = PCB.GlobalVars.PCBServer;
            if (pcbSrv == null) return null;
            return pcbSrv.GetCurrentPCBBoard();
        }

        /// <summary>Returns the currently focused project or null.</summary>
        public static IDXPProject GetCurrentProject()
        {
            try
            {
                return DXP.GlobalVars.DXPWorkSpace.DM_FocusedProject();
            }
            catch { return null; }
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
            it.AddFilter_ObjectSet(new PCB.TObjectSet(objectIds));
            it.AddFilter_AllLayers();
            it.AddFilter_Method((int)PCB.TIterationMethod.eProcessAll);
            return it;
        }

        /// <summary>Destroys a board iterator, releasing the underlying SDK resource.</summary>
        internal static void DestroyBoardIterator(IPCB_Board board, IPCB_BoardIterator it)
        {
            if (it == null) return;
            try { board.BoardIterator_Destroy(ref it); } catch { }
        }
    }
}
