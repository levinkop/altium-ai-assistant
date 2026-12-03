using System;
using System.IO;
using System.Text;
using DXP;
using EDP;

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
                    return "Error: project file created but the Altium workspace is unavailable: " + path;
                EDP.IProject prj = EDP.IWorkspaceHelper.DM_OpenProject(workspace, path, true);
                if (prj == null) return "Error: project file created but Altium could not open it: " + path;
                // Focus the new project before registering its documents.
                prj.DM_SetAsCurrentProject();
                var current = GetCurrentProject();
                if (current == null || !string.Equals(current.DM_ProjectFullPath(), path, StringComparison.OrdinalIgnoreCase))
                    return "Error: project file created but could not verify the focused project: " + path;
            }
            catch (Exception ex)
            {
                return "Error: project file created but failed to open or focus it: " + path + " (" + ex.Message + ")";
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
        /// Creates a new PCB library (.PcbLib) at <paramref name="fullPath"/> and opens it.
        /// </summary>
        public static string CreatePcbLibrary(string fullPath)
        {
            return CreateDocumentFile(fullPath, "PCBLIB");
        }

        private static string CreateDocumentFile(string fullPath, string kind)
        {
            if (kind == "SCH" || kind == "PCB")
            {
                var project = GetCurrentProject();
                if (project == null || string.IsNullOrWhiteSpace(project.DM_ProjectFullPath()))
                    return "Error: select a saved project before creating a schematic or PCB document.";
            }
            string resolved = ResolveCreatePath(fullPath, kind);
            if (resolved == null) return "Error: fullPath is required.";

            if (File.Exists(resolved))
            {
                // Idempotent create-or-open: an existing library/sheet/PCB doc is opened
                // and brought to the front so the caller can continue working on it
                // (e.g. sch_lib_add_symbol on the now-open library) instead of failing.
                string opened = OpenDocument(resolved);
                if (ToolResult.From(opened).IsError)
                    return "Error: file already exists at " + resolved + " and could not be opened: " + opened;
                string addError = AddToCurrentProject(resolved, kind == "SCH" || kind == "PCB");
                if (addError != null) return "Error: opened " + resolved + " but could not add it to the current project: " + addError;
                return "'" + kind + "' file already exists at " + resolved + " - opened it. Use the " +
                    (kind == "SCHLIB" ? "sch_lib_*" : kind == "PCBLIB" ? "pcb_lib_*" : "edit") +
                    " tools to continue working on this document.";
            }

            try
            {
                if (kind == "SCH" || kind == "SCHLIB")
                    StartSchServer();
                else
                    StartPcbServer();

                string dir = Path.GetDirectoryName(resolved);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                // A previous save may have left an open, named document without a file.
                // Reuse it instead of creating a second document with the same name.
                RT_ClientServerInterface.IServerDocument doc = DXP.GlobalVars.Client.GetDocumentByPath(resolved);
                if (doc == null)
                    doc = DXP.Utils.CreateNewDocumentFromDocumentKind(kind);
                if (doc == null)
                    return "Error: Altium could not create a '" + kind + "' document.";
                DXP.GlobalVars.Client.ShowDocument(doc);
                doc.SetModified(true);
                bool saved = doc.DoSafeChangeFileNameAndSave(resolved, kind);
                if ((!saved || !File.Exists(resolved)) && string.Equals(doc.GetFileName(), resolved, StringComparison.OrdinalIgnoreCase))
                {
                    doc.SetModified(true);
                    saved = doc.DoFileSave(kind);
                }
                if (!File.Exists(resolved) && kind == "PCB")
                    saved = TrySaveNewPcbFile(doc, resolved);
                if (!saved || !File.Exists(resolved))
                {
                    LogDocumentSaveFailure(doc, resolved, kind, saved);
                    return "Error: Altium did not save the '" + kind + "' document to disk: " + resolved + ". The document remains open.";
                }

                string added = AddToCurrentProject(resolved, kind == "SCH" || kind == "PCB");
                if (added != null)
                    return "Error: document saved at " + resolved + " but could not be added to the current project: " + added;
                return "Created '" + kind + "' document: " + resolved;
            }
            catch (Exception ex)
            {
                return "Error creating '" + kind + "' document: " + ex.Message;
            }
        }

        private static bool TrySaveNewPcbFile(RT_ClientServerInterface.IServerDocument doc, string target)
        {
            if (File.Exists(target) || !string.Equals(doc.GetFileName(), target, StringComparison.OrdinalIgnoreCase))
                return false;
            try
            {
                var board = GetCurrentBoard();
                if (board == null || !string.Equals(board.GetState_FileName(), target, StringComparison.OrdinalIgnoreCase))
                    return false;
                var extended = FindSdkType("PCB.IPCB_BoardEx");
                if (extended == null || !extended.IsInstanceOfType(board)) return false;
                var save = extended.GetMethod("SaveToPCBFile");
                if (save == null) return false;
                save.Invoke(board, new object[] { target });
                return File.Exists(target) && new FileInfo(target).Length > 0;
            }
            catch (Exception ex)
            {
                LogCatch("TrySaveNewPcbFile", ex);
                return false;
            }
        }

        private static void LogDocumentSaveFailure(RT_ClientServerInterface.IServerDocument doc, string target, string kind, bool result)
        {
            try
            {
                ServerLog.Write("SDK", "Document save failed: target=" + target + ", kind=" + kind +
                    ", reported=" + result + ", file=" + doc.GetFileName() +
                    ", modified=" + doc.GetModified() + ", ownSave=" + doc.GetSupportsOwnSave() +
                    ", exists=" + File.Exists(target));
            }
            catch (Exception ex) { LogCatch("LogDocumentSaveFailure", ex); }
        }

        /// <summary>
        /// Resolves the target path for a new document. Accepts a full path, a relative
        /// path, a bare file name, or an empty string - anything that is not a rooted
        /// absolute path is placed into the current project's folder (or, when no project
        /// is open, into the default AI Projects folder (Documents\AI Projects)), so new
        /// files can be created even when no project/document is open in Altium.
        /// </summary>
        private static string ResolveCreatePath(string fullPath, string kind)
        {
            string defaultDir = DefaultCreateDir();
            if (string.IsNullOrWhiteSpace(fullPath))
            {
                string defaultName;
                switch (kind)
                {
                    case "SCH": defaultName = "Sheet1.SchDoc"; break;
                    case "PCB": defaultName = "PCB1.PcbDoc"; break;
                    case "SCHLIB": defaultName = "NewLibrary.SchLib"; break;
                    case "PCBLIB": defaultName = "Footprints.PcbLib"; break;
                    default: defaultName = "NewDocument" + kind; break;
                }
                return Path.Combine(defaultDir, defaultName);
            }

            try
            {
                if (Path.IsPathRooted(fullPath))
                    return fullPath;
            }
            catch (Exception ex) { LogCatch("ResolveCreatePath", ex); }

            return Path.GetFullPath(Path.Combine(defaultDir, fullPath));
        }

        /// <summary>Directory used for new documents when no explicit path is given: the
        /// current project's folder when a project is open, otherwise Documents\AI Projects.</summary>
        private static string DefaultCreateDir()
        {
            try
            {
                IDXPProject prj = GetCurrentProject();
                if (prj != null)
                {
                    string full = prj.DM_ProjectFullPath();
                    if (!string.IsNullOrWhiteSpace(full))
                    {
                        string dir = System.IO.Path.GetDirectoryName(full);
                        if (!string.IsNullOrWhiteSpace(dir))
                            return dir;
                    }
                }
            }
            catch (Exception ex) { LogCatch("DefaultCreateDir", ex); }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AI Projects");
        }

        private static string AddToCurrentProject(string fullPath, bool projectRequired)
        {
            try
            {
                IDXPProject prj = GetCurrentProject();
                if (prj == null || string.IsNullOrWhiteSpace(prj.DM_ProjectFullPath()))
                    return projectRequired ? "No saved project is selected; the document is a standalone file." : null;
                if (prj.Internal_DM_GetDocumentFromPath(fullPath) == null)
                    prj.DM_AddSourceDocument(fullPath);
                if (prj.Internal_DM_GetDocumentFromPath(fullPath) == null)
                    return "Altium did not register the document.";
                return null;
            }
            catch (Exception ex)
            {
                LogCatch("AddToCurrentProject", ex);
                return ex.Message;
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
                RT_ClientServerInterface.IDXPDocument doc = DXP.GlobalVars.DXPWorkSpace.DM_FocusedDocument();
                if (doc == null)
                    return "Error: no document is focused.";
                string kind = doc.DM_DocumentKind() ?? "";
                string current = doc.DM_FullPath();

                RT_ClientServerInterface.IServerDocument serverDoc = DXP.GlobalVars.Client.GetDocumentByPath(current);
                if (serverDoc == null)
                    return "Error: could not access the focused document.";

                if (!string.IsNullOrWhiteSpace(fullPath))
                {
                    string dir = Path.GetDirectoryName(fullPath);
                    if (!string.IsNullOrEmpty(dir))
                        Directory.CreateDirectory(dir);
                }

                string target = string.IsNullOrWhiteSpace(fullPath) ? serverDoc.GetFileName() : fullPath;
                if (string.IsNullOrWhiteSpace(target))
                    return "Error: the document has no file path; provide fullPath.";
                if (!File.Exists(target))
                    serverDoc.SetModified(true);
                bool saved = !string.IsNullOrWhiteSpace(fullPath) &&
                    !string.Equals(serverDoc.GetFileName(), fullPath, StringComparison.OrdinalIgnoreCase)
                    ? serverDoc.DoSafeChangeFileNameAndSave(fullPath, kind)
                    : serverDoc.DoSafeFileSave(kind);
                if (!File.Exists(target) && string.Equals(kind, "PCB", StringComparison.OrdinalIgnoreCase))
                    saved = TrySaveNewPcbFile(serverDoc, target);
                if (!saved)
                {
                    LogDocumentSaveFailure(serverDoc, target, kind, saved);
                    return "Error: Altium could not save the document.";
                }

                string savedTo = serverDoc.GetFileName();
                if (!File.Exists(target) || !string.Equals(savedTo, target, StringComparison.OrdinalIgnoreCase))
                {
                    LogDocumentSaveFailure(serverDoc, target, kind, saved);
                    return "Error: Altium did not save the document to disk: " + target;
                }
                return string.IsNullOrWhiteSpace(fullPath)
                    ? "Saved: " + savedTo
                    : "Saved to " + savedTo;
            }
            catch (Exception ex)
            {
                return "Error saving document: " + ex.Message;
            }
        }
    }
}
