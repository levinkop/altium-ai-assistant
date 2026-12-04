extern alias SDKInterfaces;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using DXP;
using PCB;

namespace AI.Assistant
{
    /// <summary>
    /// Project document/parameter management, save-all/close, STEP export and fabrication
    /// output generation through Altium output jobs (Gerber, NC drill, ODB++, IPC-2581,
    /// pick and place, test points, PDF, netlist, BOM). Every public static method with
    /// simple parameters is auto-registered as an MCP tool by <see cref="SdkToolGenerator"/>.
    /// </summary>
    public static partial class AltiumHelper
    {
        // ------------------------------------------------------------------ project documents

        /// <summary>Adds an existing document on disk to the current project.</summary>
        public static string ProjectAddDocument(string fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath)) return "Error: fullPath is required.";
            IDXPProject prj = GetCurrentProject();
            if (prj == null) return "Error: no project is open.";

            try
            {
                string projectPath = prj.DM_ProjectFullPath();
                if (string.IsNullOrWhiteSpace(projectPath) || !Path.IsPathRooted(projectPath) || !File.Exists(projectPath))
                    return "Error: select a saved project before adding a document.";
                fullPath = Path.GetFullPath(Path.IsPathRooted(fullPath) ? fullPath : Path.Combine(Path.GetDirectoryName(projectPath), fullPath));
                if (!File.Exists(fullPath)) return "Error: file not found: " + fullPath;
                string error = AddToProject(prj, projectPath, fullPath, true);
                if (error != null) return "Error: could not add or save document " + fullPath + ": " + error;
                return "Verified document in project " + projectPath + ": " + fullPath;
            }
            catch (Exception ex) { return "Error: " + ex.Message; }
        }

        /// <summary>Removes a document from the current project (the file on disk is kept).</summary>
        public static string ProjectRemoveDocument(string fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath)) return "Error: fullPath is required.";
            IDXPProject prj = GetCurrentProject();
            if (prj == null) return "Error: no project is open.";
            try
            {
                prj.DM_RemoveSourceDocument(fullPath);
                return "Removed document from the project: " + fullPath;
            }
            catch (Exception ex) { return "Error: " + ex.Message; }
        }

        /// <summary>Sets a project parameter (name/value pair stored in the .PrjPcb).</summary>
        public static string ProjectSetParameter(string name, string value)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Error: name is required.";
            IDXPProject prj = GetCurrentProject();
            if (prj == null) return "Error: no project is open.";
            try
            {
                if (SafeBool(() => prj.DM_GetParameterExist(name))) prj.DM_SetParameter(name, value ?? "");
                else prj.DM_AddParameter(name, value ?? "");
                return "Set project parameter " + name + " = " + (value ?? "") + ".";
            }
            catch (Exception ex) { return "Error: " + ex.Message; }
        }

        /// <summary>Lists all project parameters from the .PrjPcb.</summary>
        public static List<Dictionary<string, object>> ProjectGetParameters()
        {
            var result = new List<Dictionary<string, object>>();
            IDXPProject prj = GetCurrentProject();
            if (prj == null) return result;
            int n = SafeInt(() => prj.DM_GetParameterCount());
            for (int i = 0; i < n; i++)
            {
                result.Add(new Dictionary<string, object>
                {
                    ["Name"] = SafeStr(() => prj.DM_GetParameterName(i)),
                    ["Value"] = SafeStr(() => prj.DM_GetParameterValue(i))
                });
            }
            return result;
        }

        /// <summary>Saves every modified document of the current project (and the project file).</summary>
        public static string SaveAllDocuments()
        {
            IDXPProject prj = GetCurrentProject();
            if (prj == null) return "Error: no project is open.";
            int saved = 0, failed = 0;
            var paths = new List<string>();
            int n = SafeInt(() => prj.DM_LogicalDocumentCount());
            for (int i = 0; i < n; i++)
            {
                IDXPDocument d = prj.Internal_DM_LogicalDocuments(i) as IDXPDocument;
                if (d == null) continue;
                string path = SafeStr(() => d.DM_FullPath());
                if (!string.IsNullOrWhiteSpace(path)) paths.Add(path);
                else { failed++; ServerLog.Write("SDK", "SaveAllDocuments: project document has no path"); }
            }
            string projectPath = SafeStr(() => prj.DM_ProjectFullPath());
            if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
                return "Error: project has no existing saved project file; cannot verify project membership.";

            foreach (string path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    RT_ClientServerInterface.IServerDocument doc = DXP.GlobalVars.Client.GetDocumentByPath(path);
                    if (doc == null)
                    {
                        if (!File.Exists(path)) { failed++; ServerLog.Write("SDK", "SaveAllDocuments: missing closed document " + path); }
                        continue;
                    }
                    bool modified = false;
                    try { modified = doc.GetModified(); } catch (Exception ex) { Catch.Log(ex); }
                    if (!modified && File.Exists(path)) continue;
                    if (!modified) doc.SetModified(true);
                    string kind = GetDocumentKindByPath(path);
                    if (doc.DoSafeFileSave(kind) && File.Exists(path)) saved++; else failed++;
                }
                catch (Exception ex) { LogCatch("SaveAllDocuments." + path, ex); failed++; }
            }
            string projectError = SaveProjectFile(prj, projectPath);
            if (projectError != null) { failed++; ServerLog.Write("SDK", "SaveAllDocuments: " + projectError); }
            return (failed > 0 ? "Error: " : "") + "Saved " + saved + " document(s) in project " + projectPath +
                (failed > 0 ? ", " + failed + " failed or missing on disk" + (projectError != null ? "; project save: " + projectError : "") : "; project file saved") + ".";
        }

        /// <summary>Closes a document by full path (saves it first when modified).</summary>
        public static string CloseDocument(string fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath)) return "Error: fullPath is required.";
            try
            {
                RT_ClientServerInterface.IServerDocument doc = DXP.GlobalVars.Client.GetDocumentByPath(fullPath);
                if (doc == null) return "Error: document is not open: " + fullPath;
                bool modified = false;
                try { modified = doc.GetModified(); } catch (Exception ex) { Catch.Log(ex); }
                if (modified || !File.Exists(fullPath))
                {
                    if (!modified) doc.SetModified(true);
                    string kind = GetDocumentKindByPath(fullPath);
                    if (!doc.DoSafeFileSave(kind) || !File.Exists(fullPath)) return "Error: could not save " + fullPath + " before closing; the document remains open.";
                }
                DXP.GlobalVars.Client.CloseDocument(doc);
                return "Closed document: " + fullPath;
            }
            catch (Exception ex) { return "Error: " + ex.Message; }
        }

        private static string GetDocumentKindByPath(string path)
        {
            try
            {
                string kind = DXP.GlobalVars.Client.GetDocumentKindFromDocumentPath(path);
                if (!string.IsNullOrWhiteSpace(kind)) return kind;
            }
            catch (Exception ex) { Catch.Log(ex); }
            string ext = Path.GetExtension(path ?? "").ToLowerInvariant();
            switch (ext)
            {
                case ".schdoc": return "SCH";
                case ".pcbdoc": return "PCB";
                case ".schlib": return "SCHLIB";
                case ".pcblib": return "PCBLIB";
                case ".prjpcb": return "PROJECT";
                case ".outjob": return "OUTJOB";
                default: return "PCB";
            }
        }

        // ------------------------------------------------------------------ STEP export

        /// <summary>
        /// Exports the current board as a STEP model (3D). filePath: full .step/.stp path.
        /// 3D bodies/component models present on the board are included.
        /// </summary>
        public static string PcbExportStep(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) return "Error: filePath is required.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            try
            {
                string dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);

                object srv = GetPcbServerObject();
                var exporter = ((IPCB_ServerInterface)srv).Internal_Board3DModelExporter() as IPCB_Board3DModelExporter;
                if (exporter == null) return "Error: the 3D model exporter is not available in this Altium version.";
                exporter.ExportBoard3DModel(filePath, (int)PCB.TBoard3DModelExportFormat.eBoard3DModelExportFormat_Step,
                    board, GetCurrentProject());
                return File.Exists(filePath)
                    ? "Exported STEP model: " + filePath
                    : "Error: Altium did not create " + filePath + " (is a 3D model/body present?).";
            }
            catch (Exception ex) { return "Error: " + ex.Message; }
        }

        // ------------------------------------------------------------------ output jobs

        private static object EdpWorkspace()
        {
            try { return DXP.GlobalVars.DXPWorkSpace as EDP.IWorkspace; }
            catch (Exception ex) { LogCatch("EdpWorkspace", ex); return null; }
        }

        private static EDP.IWSM_OutputJobDocument GetOutjobDocument(string path, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                error = "output job not found: " + path;
                return null;
            }
            try
            {
                object ws = EdpWorkspace();
                object doc = null;
                if (ws != null) doc = ((EDP.IWorkspace)ws).Internal_DM_GetOutputJobDocumentByPath(path);
                if (doc == null)
                {
                    // Fallback for hosts where the workspace object does not expose EDP.IWorkspace.
                    object raw = DXP.GlobalVars.DXPWorkSpace;
                    MethodInfo m = raw.GetType().GetMethod("Internal_DM_GetOutputJobDocumentByPath",
                        BindingFlags.Public | BindingFlags.Instance);
                    if (m != null) doc = m.Invoke(raw, new object[] { path });
                }
                var result = doc as EDP.IWSM_OutputJobDocument;
                if (result == null) error = "not an output job document: " + path;
                return result;
            }
            catch (Exception ex) { error = ex.Message; return null; }
        }

        private static string EnsureOutjobOpen(string path)
        {
            if (File.Exists(path))
            {
                try
                {
                    if (DXP.GlobalVars.Client.IsDocumentOpen(path)) return null;
                }
                catch (Exception ex) { Catch.Log(ex); }
                foreach (string kind in new[] { "OUTJOB", "OUTPUTJOB", "OUT_JOB" })
                {
                    try
                    {
                        RT_ClientServerInterface.IServerDocument doc = DXP.GlobalVars.Client.OpenDocument(kind, path);
                        if (doc != null) return null;
                    }
                    catch (Exception ex) { Catch.Log(ex); }
                }
                return "could not open the output job: " + path;
            }

            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            foreach (string kind in new[] { "OUTJOB", "OUTPUTJOB", "OUT_JOB" })
            {
                try
                {
                    RT_ClientServerInterface.IServerDocument doc = DXP.Utils.CreateNewDocumentFromDocumentKind(kind);
                    if (doc == null) continue;
                    doc.SetFileName(path);
                    if (!doc.DoFileSave(kind) || !File.Exists(path)) continue;
                    try { prjAddDocument(path); } catch (Exception ex) { Catch.Log(ex); }
                    try { DXP.GlobalVars.Client.ShowDocument(doc); } catch (Exception ex) { Catch.Log(ex); }
                    return null;
                }
                catch (Exception ex) { Catch.Log(ex); }
            }
            return "this Altium version could not create an output job document.";
        }

        private static void prjAddDocument(string path)
        {
            IDXPProject prj = GetCurrentProject();
            if (prj != null) prj.DM_AddSourceDocument(path);
        }

        /// <summary>
        /// Creates a new output job (.OutJob) next to the project (or at filePath) and opens it.
        /// Returns the full path - use it with outjob_add_output / outjob_generate.
        /// </summary>
        public static string OutjobCreate(string filePath = null)
        {
            IDXPProject prj = GetCurrentProject();
            string path = filePath;
            if (string.IsNullOrWhiteSpace(path))
                path = Path.Combine(ProjectDirOrDocuments(prj), "AI_Outputs.OutJob");
            if (!path.EndsWith(".OutJob", StringComparison.OrdinalIgnoreCase)) path += ".OutJob";

            string openError = EnsureOutjobOpen(path);
            if (openError != null) return "Error: " + openError;
            return "Output job ready: " + path;
        }

        /// <summary>Current project folder, or the default AI Projects folder when none is open.</summary>
        private static string ProjectDirOrDocuments(IDXPProject prj)
        {
            string projectPath = prj == null ? null : SafeStr(() => prj.DM_ProjectFullPath());
            string dir = string.IsNullOrWhiteSpace(projectPath) ? null : Path.GetDirectoryName(projectPath);
            return string.IsNullOrWhiteSpace(dir)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AI Projects")
                : dir;
        }

        /// <summary>
        /// Adds an output to an output job and generates its files. output: gerber|nc_drill|
        /// odb++|ipc2581|pick_and_place|testpoint|pdf|netlist|bom, or an explicit
        /// "Category|PredefinedName" pair. outjobPath empty = the current project's AI_Outputs.OutJob
        /// (created if needed). outputDir empty = the project's output folder.
        /// </summary>
        public static string OutjobAddOutput(string output, string outjobPath = null, string outputDir = null, string name = null)
        {
            if (string.IsNullOrWhiteSpace(output)) return "Error: output is required.";
            string resolved = ResolveOutjobPath(outjobPath);
            string openError = EnsureOutjobOpen(resolved);
            if (openError != null) return "Error: " + openError;

            EDP.IWSM_OutputJobDocument doc = GetOutjobDocument(resolved, out string err);
            if (doc == null) return "Error: " + err;

            string category, predefined;
            if (!ResolveOutputNames(output, out category, out predefined)) return "Error: unknown output '" + output + "'.";

            try
            {
                string outputerName = string.IsNullOrWhiteSpace(name) ? predefined : name;
                int existing = SafeInt(() => doc.GetState_OutputerCount());
                for (int i = 0; i < existing; i++)
                {
                    var o = doc.Internal_GetState_Outputer(i) as EDP.IOutputer;
                    if (o == null) continue;
                    string view = SafeStr(() => o.DM_ViewName());
                    string description = SafeStr(() => o.DM_GetDescription());
                    if (string.Equals(view, outputerName, StringComparison.OrdinalIgnoreCase)
                        || (!string.IsNullOrWhiteSpace(description) && description.IndexOf(predefined, StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        return "Output '" + outputerName + "' already exists in the output job (use outjob_generate to produce files).";
                    }
                }

                object created = null;
                var categories = new List<string> { category };
                if (!category.EndsWith("Outputs", StringComparison.OrdinalIgnoreCase)) categories.Add(category + " Outputs");
                if (!category.EndsWith("s", StringComparison.OrdinalIgnoreCase)) categories.Add(category + "s");
                var predefinedNames = new List<string> { predefined };
                if (!predefined.EndsWith("Files", StringComparison.OrdinalIgnoreCase)) predefinedNames.Add(predefined + " Files");
                foreach (string cat in categories)
                {
                    foreach (string pre in predefinedNames)
                    {
                        try { created = doc.Internal_CreateOutputer(cat, pre, outputerName); }
                        catch (Exception ex) { Catch.Log(ex); created = null; }
                        if (created != null) { category = cat; predefined = pre; break; }
                    }
                    if (created != null) break;
                }
                var outputer = created as EDP.IOutputer;
                if (outputer == null)
                    return "Error: Altium did not create the '" + category + " / " + predefined + "' output (name may differ in this version).";

                string dir = ResolveOutputDir(outputDir);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    try
                    {
                        int mediums = doc.GetState_OutputMediumCount();
                        for (int i = 0; i < mediums; i++)
                        {
                            var medium = doc.Internal_GetState_OutputMedium(i) as EDP.IOutputMedium;
                            if (medium != null) medium.SetState_OutputPath(dir);
                        }
                    }
                    catch (Exception ex) { LogCatch("OutjobAddOutput.Mediums", ex); }
                }
                try { doc.EndModifyOutputer(); } catch (Exception ex) { Catch.Log(ex); }

                return "Added output '" + outputerName + "' (" + category + " / " + predefined + ") to " + Path.GetFileName(resolved) + ".";
            }
            catch (Exception ex) { return "Error: " + ex.Message; }
        }

        /// <summary>
        /// Generates all outputs of an output job into outputDir (empty = the job's/project's
        /// output folder). Returns per-output success/failure.
        /// </summary>
        public static string OutjobGenerate(string outjobPath = null, string outputDir = null)
        {
            string resolved = ResolveOutjobPath(outjobPath);
            string openError = EnsureOutjobOpen(resolved);
            if (openError != null) return "Error: " + openError;
            EDP.IWSM_OutputJobDocument doc = GetOutjobDocument(resolved, out string err);
            if (doc == null) return "Error: " + err;

            string dir = ResolveOutputDir(outputDir);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);

            try
            {
                int count = doc.GetState_OutputerCount();
                if (count == 0) return "Error: the output job has no outputs - add them with outjob_add_output.";
                int ok = 0, failed = 0;
                var details = new List<string>();
                for (int i = 0; i < count; i++)
                {
                    var outputer = doc.Internal_GetState_Outputer(i) as EDP.IOutputer;
                    if (outputer == null) continue;
                    string label = SafeStr(() => outputer.DM_GetDescription());
                    if (string.IsNullOrWhiteSpace(label)) label = SafeStr(() => outputer.DM_GeneratorName());
                    try
                    {
                        bool done;
                        if (string.IsNullOrWhiteSpace(dir))
                        {
                            string generated = null;
                            done = outputer.DM_Generate_OutputFiles(ref generated);
                        }
                        else done = outputer.DM_Generate_OutputFilesTo(dir, null);
                        if (done) ok++; else failed++;
                        details.Add(label + ": " + (done ? "ok" : "failed"));
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        details.Add(label + ": " + ex.Message);
                    }
                }
                return DesignJson.ToJson(new Dictionary<string, object>
                {
                    ["outjob"] = resolved,
                    ["output_dir"] = dir,
                    ["succeeded"] = ok,
                    ["failed"] = failed,
                    ["details"] = details
                });
            }
            catch (Exception ex) { return "Error: " + ex.Message; }
        }

        /// <summary>Lists the outputs configured in an output job.</summary>
        public static List<Dictionary<string, object>> OutjobListOutputs(string outjobPath = null)
        {
            var result = new List<Dictionary<string, object>>();
            string resolved = ResolveOutjobPath(outjobPath);
            if (!File.Exists(resolved)) return result;
            EnsureOutjobOpen(resolved);
            EDP.IWSM_OutputJobDocument doc = GetOutjobDocument(resolved, out string err);
            if (doc == null)
            {
                result.Add(new Dictionary<string, object> { ["error"] = err });
                return result;
            }
            int count = SafeInt(() => doc.GetState_OutputerCount());
            for (int i = 0; i < count; i++)
            {
                var outputer = doc.Internal_GetState_Outputer(i) as EDP.IOutputer;
                if (outputer == null) continue;
                result.Add(new Dictionary<string, object>
                {
                    ["Name"] = SafeStr(() => outputer.DM_ViewName()),
                    ["Description"] = SafeStr(() => outputer.DM_GetDescription()),
                    ["Generator"] = SafeStr(() => outputer.DM_GeneratorName()),
                    ["Document"] = SafeStr(() => outputer.DM_GetDocumentPath()),
                    ["Variant"] = SafeStr(() => outputer.DM_GetState_VariantName())
                });
            }
            return result;
        }

        /// <summary>
        /// One-call fabrication/assembly output: creates/reuses AI_Outputs.OutJob, adds the
        /// requested outputs (comma list: gerber,nc_drill,pick_and_place,odb,ipc2581,
        /// testpoint,pdf,bom,netlist) and generates them into outputDir.
        /// </summary>
        public static string PcbExportOutputs(string outputDir, string outputs = "gerber,nc_drill,pick_and_place")
        {
            if (string.IsNullOrWhiteSpace(outputDir)) return "Error: outputDir is required.";
            IDXPProject prj = GetCurrentProject();
            if (prj == null) return "Error: no project is open.";

            string outjob = Path.Combine(ProjectDirOrDocuments(prj), "AI_Outputs.OutJob");
            string openError = EnsureOutjobOpen(outjob);
            if (openError != null) return "Error: " + openError;

            var added = new List<string>();
            var addErrors = new List<string>();
            foreach (string raw in (outputs ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string r = OutjobAddOutput(raw.Trim(), outjob, outputDir);
                if (r.StartsWith("Error", StringComparison.OrdinalIgnoreCase)) addErrors.Add(raw.Trim() + ": " + r);
                else added.Add(raw.Trim());
            }

            string gen = OutjobGenerate(outjob, outputDir);
            return DesignJson.ToJson(new Dictionary<string, object>
            {
                ["outjob"] = outjob,
                ["requested"] = outputs,
                ["added"] = added,
                ["add_errors"] = addErrors,
                ["generate"] = gen
            });
        }

        // ------------------------------------------------------------------ output job helpers

        private static string ResolveOutjobPath(string outjobPath)
        {
            if (!string.IsNullOrWhiteSpace(outjobPath)) return outjobPath;
            return Path.Combine(ProjectDirOrDocuments(GetCurrentProject()), "AI_Outputs.OutJob");
        }

        private static string ResolveOutputDir(string outputDir)
        {
            if (!string.IsNullOrWhiteSpace(outputDir)) return outputDir;
            IDXPProject prj = GetCurrentProject();
            string outPath = prj == null ? null : SafeStr(() => prj.DM_GetOutputPath());
            if (!string.IsNullOrWhiteSpace(outPath)) return outPath;
            string full = prj == null ? null : SafeStr(() => prj.DM_ProjectFullPath());
            if (!string.IsNullOrWhiteSpace(full))
            {
                string dir = Path.GetDirectoryName(full);
                if (!string.IsNullOrWhiteSpace(dir)) return Path.Combine(dir, "Outputs");
            }
            return null;
        }

        private static bool ResolveOutputNames(string output, out string category, out string predefined)
        {
            category = null;
            predefined = null;
            string o = (output ?? "").Trim();
            if (o.IndexOf('|') > 0)
            {
                string[] parts = o.Split('|');
                category = parts[0].Trim();
                predefined = parts[1].Trim();
                return !string.IsNullOrWhiteSpace(category) && !string.IsNullOrWhiteSpace(predefined);
            }
            switch (o.ToLowerInvariant().Replace(" ", "").Replace("-", "").Replace("_", ""))
            {
                case "gerber": case "gerbers": category = "Fabrication"; predefined = "Gerber Files"; return true;
                case "ncdrill": case "drill": case "drillfile": case "ncdrillfiles": category = "Fabrication"; predefined = "NC Drill Files"; return true;
                case "odb": case "odb++": case "odb++files": category = "Fabrication"; predefined = "ODB++ Files"; return true;
                case "ipc2581": case "ipc": category = "Fabrication"; predefined = "IPC-2581"; return true;
                case "pickandplace": case "pickplace": case "pnp": case "posfile": category = "Assembly"; predefined = "Pick and Place Report"; return true;
                case "testpoint": case "testpoints": category = "Assembly"; predefined = "Test Point Report"; return true;
                case "pdf": case "smartpdf": category = "Documentation"; predefined = "PDF3"; return true;
                case "netlist": case "protel": category = "Netlist"; predefined = "Protel"; return true;
                case "bom": case "billofmaterials": category = "Report"; predefined = "Bill of Materials"; return true;
            }
            return false;
        }
    }
}
