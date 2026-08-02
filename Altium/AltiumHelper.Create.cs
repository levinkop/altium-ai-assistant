using System;
using System.Globalization;
using System.IO;
using System.Text;
using DXP;
using EDP;
using SCH;

namespace AI.Assistant
{
    /// <summary>
    /// Creation helpers: projects, schematic sheets, PCB documents and libraries.
    /// Every public static method with simple parameters is auto-registered as an MCP tool
    /// by <see cref="SdkToolGenerator"/>. All SDK access is expected to run on Altium's
    /// main thread (the tool invoker marshals calls automatically).
    /// </summary>
    public static partial class AltiumHelper
    {
        private const string ProjectTemplate =
            "[Design]\r\n" +
            "Version=1.0\r\n" +
            "HierarchyMode=0\r\n" +
            "ChannelRoomNamingStyle=0\r\n" +
            "ChannelDesignatorFormatString=$Component_$RoomName\r\n" +
            "ChannelRoomLevelSeperator=_\r\n" +
            "OpenOutputs=1\r\n" +
            "ArchiveProject=0\r\n" +
            "TimestampOutput=0\r\n" +
            "SeparateFolders=0\r\n" +
            "TemplateLocationPath=\r\n" +
            "PinSwapBy_Netlabel=1\r\n" +
            "PinSwapBy_Pin=1\r\n" +
            "AllowPortNetNames=0\r\n" +
            "AllowSheetEntryNetNames=1\r\n" +
            "AppendSheetNumberToLocalNets=0\r\n" +
            "NetlistSinglePinNets=0\r\n" +
            "DefaultConfiguration=Default Configuration\r\n" +
            "UserID=0xFFFFFFFF\r\n" +
            "DefaultPcbProtel=1\r\n" +
            "DefaultPcbPcad=0\r\n" +
            "ReorderDocumentsOnCompile=1\r\n" +
            "NameNetsHierarchically=0\r\n" +
            "PowerPortNamesTakePriority=0\r\n" +
            "AutoSheetNumbering=0\r\n" +
            "AutoCrossReferences=0\r\n" +
            "NewIndexingOfSheetSymbols=1\r\n" +
            "PushECOToAnnotationFile=1\r\n" +
            "DItemRevisionGUID=\r\n" +
            "ReportSuppressedErrorsInMessages=0\r\n" +
            "IsProjectConflictPreventionWarningsEnabled=1\r\n" +
            "ConstraintManagerFlow=0\r\n" +
            "IsVirtualBomDocumentRemoved=0\r\n" +
            "OutputPath=\r\n" +
            "LogFolderPath=\r\n" +
            "ManagedProjectGUID=\r\n" +
            "IncludeDesignInRelease=0\r\n" +
            "CrossRefSheetStyle=1\r\n" +
            "CrossRefLocationStyle=1\r\n" +
            "CrossRefPorts=3\r\n" +
            "CrossRefCrossSheets=1\r\n" +
            "CrossRefSheetEntries=0\r\n" +
            "CrossRefFollowFromMainSettings=1\r\n\r\n" +
            "[Preferences]\r\n" +
            "PrefsVaultGUID=\r\n" +
            "PrefsRevisionGUID=\r\n";

        /// <summary>
        /// Creates a new PCB project (.PrjPcb) on disk and opens it in Altium.
        /// Uses the current user's Documents folder when <paramref name="directory"/> is empty.
        /// </summary>
        public static string CreateProject(string projectName, string directory)
        {
            if (string.IsNullOrWhiteSpace(projectName))
                return "Error: projectName is required.";
            if (string.IsNullOrWhiteSpace(directory))
                directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AI Projects");

            string name = projectName.Trim();
            if (!name.EndsWith(".PrjPcb", StringComparison.OrdinalIgnoreCase))
                name += ".PrjPcb";

            string path = Path.Combine(directory, name);
            if (File.Exists(path))
                return "Error: project already exists at " + path;

            try
            {
                Directory.CreateDirectory(directory);
                File.WriteAllText(path, ProjectTemplate, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                return "Error: could not write project file: " + ex.Message;
            }

            try
            {
                var workspace = DXP.GlobalVars.DXPWorkSpace as EDP.IWorkspace;
                if (workspace == null)
                    return "Created project file (could not open it in Altium): " + path;
                EDP.IWorkspaceHelper.DM_OpenProject(workspace, path, true);
            }
            catch (Exception ex)
            {
                return "Created project file but failed to open it: " + path + " (" + ex.Message + ")";
            }
            return "Created and opened project: " + path;
        }

        /// <summary>
        /// Creates a new schematic sheet (.SchDoc) at <paramref name="fullPath"/>,
        /// saves it and adds it to the current project when one is open.
        /// </summary>
        public static string CreateSchematicSheet(string fullPath)
        {
            return CreateDocumentFile(fullPath, "SCH");
        }

        /// <summary>
        /// Creates a new PCB document (.PcbDoc) at <paramref name="fullPath"/>,
        /// saves it and adds it to the current project when one is open.
        /// </summary>
        public static string CreatePcbDocument(string fullPath)
        {
            return CreateDocumentFile(fullPath, "PCB");
        }

        /// <summary>
        /// Creates a new schematic library (.SchLib) at <paramref name="fullPath"/> and opens it.
        /// </summary>
        public static string CreateSchLibrary(string fullPath)
        {
            return CreateDocumentFile(fullPath, "SCHLIB");
        }

        /// <summary>
        /// Creates a new PCB library (.PcbLib) at <paramref name="fullPath"/> and opens it.
        /// </summary>
        public static string CreatePcbLibrary(string fullPath)
        {
            return CreateDocumentFile(fullPath, "PCBLIB");
        }

        private static string CreateDocumentFile(string fullPath, string kind)
        {
            if (string.IsNullOrWhiteSpace(fullPath))
                return "Error: fullPath is required.";
            if (File.Exists(fullPath))
                return "Error: file already exists at " + fullPath;

            try
            {
                if (kind == "SCH" || kind == "SCHLIB")
                    StartSchServer();
                else
                    StartPcbServer();

                string dir = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                IServerDocument doc = DXP.Utils.CreateNewDocumentFromDocumentKind(kind);
                if (doc == null)
                    return "Error: Altium could not create a '" + kind + "' document.";
                doc.SetFileName(fullPath);
                if (!doc.DoFileSave(kind))
                    return "Error: Altium could not save the '" + kind + "' document to " + fullPath;

                AddToCurrentProject(fullPath);
                DXP.GlobalVars.Client.ShowDocument(doc);
                return "Created '" + kind + "' document: " + fullPath;
            }
            catch (Exception ex)
            {
                return "Error creating '" + kind + "' document: " + ex.Message;
            }
        }

        private static void AddToCurrentProject(string fullPath)
        {
            try
            {
                IDXPProject prj = GetCurrentProject();
                if (prj != null && !string.IsNullOrEmpty(fullPath) && File.Exists(fullPath))
                    prj.DM_AddSourceDocument(fullPath);
            }
            catch
            {
            }
        }

        /// <summary>
        /// Saves the currently focused document in Altium. When <paramref name="fullPath"/>
        /// is given, the document is saved (as) to that path (e.g. inside the project folder).
        /// </summary>
        public static string SaveDocument(string fullPath = null)
        {
            try
            {
                IDXPDocument doc = DXP.GlobalVars.DXPWorkSpace.DM_FocusedDocument();
                if (doc == null)
                    return "Error: no document is focused.";
                string file = doc.DM_FileName();
                string kind = doc.DM_DocumentKind() ?? "";
                string current = doc.DM_FullPath();

                object sdObj = DXP.GlobalVars.Client.Internal_GetDocumentByPath(current);
                IServerDocument serverDoc = sdObj as IServerDocument;
                if (serverDoc == null)
                    return "Error: could not access the focused document.";

                if (!string.IsNullOrWhiteSpace(fullPath))
                {
                    string dir = Path.GetDirectoryName(fullPath);
                    if (!string.IsNullOrEmpty(dir))
                        Directory.CreateDirectory(dir);
                    serverDoc.SetFileName(fullPath);
                }

                if (!serverDoc.DoFileSave(kind))
                    return "Error: Altium could not save the document.";

                string savedTo = serverDoc.GetFileName();
                return string.IsNullOrWhiteSpace(fullPath)
                    ? "Saved: " + savedTo
                    : "Saved to " + savedTo;
            }
            catch (Exception ex)
            {
                return "Error saving document: " + ex.Message;
            }
        }

        /// <summary>
        /// Places a component from an installed library onto the currently open schematic sheet.
        /// <paramref name="locationMm"/> is "x,y" in millimeters (e.g. "100,80").
        /// </summary>
        public static string PlaceSchematicComponent(string libReference, string libraryName, string locationMm)
        {
            if (string.IsNullOrWhiteSpace(libReference))
                return "Error: libReference is required.";
            if (string.IsNullOrWhiteSpace(libraryName))
                return "Error: libraryName is required.";

            try
            {
                StartSchServer();
                var srv = SCH.GlobalVars.SchServer;
                if (srv == null)
                    return "Error: schematic server is not running.";

                var doc = srv.Internal_GetCurrentSchDocument() as SCH.ISch_Document;
                if (doc == null)
                    return "Error: no schematic document is open. Create/open a sheet first (create_schematic_sheet / open_document).";

                var comp = srv.Internal_LoadComponentFromLibrary(libReference, libraryName) as SCH.ISch_Component;
                if (comp == null)
                    return "Error: component '" + libReference + "' not found in library '" + libraryName + "'. " +
                           "Try list_schematic_components or pick another library reference.";

                if (!string.IsNullOrWhiteSpace(locationMm))
                {
                    if (!TryParseLocationMm(locationMm, out int xCoord, out int yCoord))
                        return "Error: locationMm must be 'x,y' in mm (e.g. '100,80').";
                    comp.SetState_Location(new DXP.Point { X = xCoord, Y = yCoord });
                }

                doc.RegisterSchObjectInContainer(comp);
                comp.GraphicallyInvalidate();
                return "Placed " + libReference + " (" + libraryName + ") at " + locationMm + " mm on " + doc.GetState_DocumentName();
            }
            catch (Exception ex)
            {
                return "Error placing schematic component: " + ex.Message;
            }
        }

        private static bool TryParseLocationMm(string locationMm, out int xCoord, out int yCoord)
        {
            xCoord = 0;
            yCoord = 0;
            string[] parts = locationMm.Split(',');
            if (parts.Length != 2)
                return false;
            if (!double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double x))
                return false;
            if (!double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double y))
                return false;
            xCoord = EDP.Utils.MMsToCoord(x);
            yCoord = EDP.Utils.MMsToCoord(y);
            return true;
        }
    }
}
