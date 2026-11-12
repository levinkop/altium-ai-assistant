using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AI.Assistant
{
    /// <summary>
    /// Design checkpoints: snapshots of the current project's files on disk (project file
    /// + schematic/PCB/library documents). Created before agent runs and on demand
    /// (checkpoint_create); listed and restored via checkpoint_list / checkpoint_restore.
    /// Restoring overwrites the project files with the snapshot - open documents may need
    /// to be reloaded in Altium. Keeps only the newest <see cref="MaxCheckpoints"/>.
    /// </summary>
    public static class DesignCheckpoint
    {
        private static readonly string[] ProjectExtensions = { ".PrjPcb", ".PrjSc", ".PrjFpg", ".PrjScad", ".LibPkg", ".PrjCmp" };
        private static readonly string[] DocumentExtensions = { ".SchDoc", ".PcbDoc", ".SchLib", ".PcbLib", ".Pcb3D", ".OutJob", ".Pcb3DLib", ".SchDot", ".PcbDot" };
        private const int MaxCheckpoints = 20;

        public static string CheckpointsDir
        {
            get
            {
                string dir = Path.Combine(MCPSettings.DataDir, "checkpoints");
                try { Directory.CreateDirectory(dir); } catch (Exception ex) { Catch.Log(ex); }
                return dir;
            }
        }

        /// <summary>Creates a checkpoint of the current project. Returns a status message.</summary>
        public static string Create()
        {
            try
            {
                string project = AltiumHelper.GetCurrentProjectName();
                if (string.IsNullOrEmpty(project) || project == "(no project)" || !File.Exists(project))
                    return "Checkpoint skipped: no project file is open/focused.";

                string folder = Path.GetDirectoryName(project);
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                    return "Checkpoint skipped: project folder not found: " + folder;

                string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                string dir = Path.Combine(CheckpointsDir, stamp + "_" + Guid.NewGuid().ToString("N").Substring(0, 6));
                Directory.CreateDirectory(dir);

                var sources = new List<string>();
                sources.Add(project);

                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    var docs = AltiumHelper.GetProjectDocuments();
                    foreach (var d in docs)
                    {
                        if (d != null && d.TryGetValue("FullPath", out object full) && full is string fp)
                        {
                            if (!string.IsNullOrEmpty(fp) && File.Exists(fp) && seen.Add(fp))
                                sources.Add(fp);
                        }
                    }
                }
                catch (Exception ex) { Catch.Log("Checkpoint.Create.Docs", ex); }

                // Fallback: scan the project folder for known design-document extensions.
                if (sources.Count == 1)
                {
                    foreach (string file in Directory.GetFiles(folder, "*.*", SearchOption.TopDirectoryOnly))
                    {
                        string ext = Path.GetExtension(file);
                        if (ProjectExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase) ||
                            DocumentExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
                        {
                            if (seen.Add(file)) sources.Add(file);
                        }
                    }
                }

                // Record where the checkpoint came from so restore knows where to write back.
                File.WriteAllText(Path.Combine(dir, "project.txt"), folder);

                int copied = 0;
                foreach (string src in sources.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    try
                    {
                        File.Copy(src, Path.Combine(dir, Path.GetFileName(src)), overwrite: true);
                        copied++;
                    }
                    catch (Exception ex) { Catch.Log("Checkpoint.Copy " + src, ex); }
                }

                Prune();
                string name = Path.GetFileName(dir);
                return "Checkpoint created: " + dir + " (" + copied + " file(s)). Restore with checkpoint_restore('" + name + "').";
            }
            catch (Exception ex)
            {
                Catch.Log("Checkpoint.Create", ex);
                return "Checkpoint failed: " + ex.Message;
            }
        }

        /// <summary>Lists stored checkpoints (name, time, file count, project folder).</summary>
        public static string List()
        {
            try
            {
                if (!Directory.Exists(CheckpointsDir))
                    return "No checkpoints yet.";

                var entries = new List<string>();
                foreach (string dir in Directory.GetDirectories(CheckpointsDir).OrderByDescending(d => Directory.GetCreationTimeUtc(d)))
                {
                    string name = Path.GetFileName(dir);
                    int count = 0;
                    string folder = "";
                    try
                    {
                        count = Directory.GetFiles(dir).Length;
                        string manifest = Path.Combine(dir, "project.txt");
                        if (File.Exists(manifest)) folder = File.ReadAllText(manifest).Trim();
                    }
                    catch (Exception ex) { Catch.Log("Checkpoint.List", ex); }
                    entries.Add(name + " - " + count + " file(s), project: " + folder);
                }
                return entries.Count == 0 ? "No checkpoints yet." : string.Join("\n", entries);
            }
            catch (Exception ex)
            {
                Catch.Log("Checkpoint.List", ex);
                return "Checkpoint list failed: " + ex.Message;
            }
        }

        /// <summary>
        /// Restores a checkpoint over the current project. Files are copied back into the
        /// project folder recorded at checkpoint time. Open documents in Altium are
        /// reopened so the on-disk state is reloaded where possible.
        /// </summary>
        public static string Restore(string name)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(name)) return "Error: checkpoint name is required (use checkpoint_list).";

                string dir = ResolveCheckpointDir(name);
                if (dir == null)
                    return "Error: checkpoint '" + name + "' not found (use checkpoint_list).";

                string manifest = Path.Combine(dir, "project.txt");
                if (!File.Exists(manifest))
                    return "Error: checkpoint is missing its manifest: " + dir;
                string targetFolder = File.ReadAllText(manifest).Trim();
                if (string.IsNullOrEmpty(targetFolder) || !Directory.Exists(targetFolder))
                    return "Error: checkpoint project folder no longer exists: " + targetFolder;

                // Never write a checkpoint over a different project's files.
                string currentProject = AltiumHelper.GetCurrentProjectName();
                if (!string.IsNullOrEmpty(currentProject) && currentProject != "(no project)")
                {
                    string currentFolder = Path.GetDirectoryName(currentProject);
                    if (!string.IsNullOrEmpty(currentFolder) &&
                        !string.Equals(currentFolder.TrimEnd('\\'), targetFolder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                        return "Error: this checkpoint belongs to " + targetFolder + ", but the focused project is in " +
                            currentFolder + ". Focus the matching project first, then restore.";
                }

                var restored = new List<string>();
                var failures = new List<string>();
                foreach (string file in Directory.GetFiles(dir))
                {
                    if (Path.GetFileName(file).Equals("project.txt", StringComparison.OrdinalIgnoreCase)) continue;
                    try
                    {
                        string dest = Path.Combine(targetFolder, Path.GetFileName(file));
                        File.Copy(file, dest, overwrite: true);
                        restored.Add(dest);
                    }
                    catch (Exception ex) { failures.Add(Path.GetFileName(file) + ": " + ex.Message); Catch.Log("Checkpoint.Restore.Copy " + file, ex); }
                }

                if (restored.Count == 0 && failures.Count > 0)
                    return "Error: nothing could be restored for checkpoint '" + Path.GetFileName(dir) + "' (" +
                        string.Join("; ", failures) + ").";
                if (failures.Count > 0)
                    ServerLog.Write("MCP", "checkpoint restore partially failed: " + string.Join("; ", failures));

                // Reopen the restored documents so Altium picks up the on-disk state.
                int reopened = 0;
                foreach (string path in restored)
                {
                    try
                    {
                        if (AltiumHelper.OpenDocument(path) != null) reopened++;
                    }
                    catch (Exception ex) { Catch.Log("Checkpoint.Restore.Open " + path, ex); }
                }

                string result = "Checkpoint '" + Path.GetFileName(dir) + "' restored: " + restored.Count + " file(s) written to " +
                    targetFolder;
                if (failures.Count > 0) result += " (" + failures.Count + " failed)";
                if (reopened < restored.Count) result += ". Reopen the project documents to view the restored state.";
                return result;
            }
            catch (Exception ex)
            {
                Catch.Log("Checkpoint.Restore", ex);
                return "Restore failed: " + ex.Message;
            }
        }

        /// <summary>Deletes the newest <paramref name="name"/> checkpoint (best-effort).</summary>
        public static string Delete(string name)
        {
            try
            {
                string dir = ResolveCheckpointDir(name);
                if (dir == null) return "Error: checkpoint '" + name + "' not found.";
                Directory.Delete(dir, recursive: true);
                return "Checkpoint deleted: " + Path.GetFileName(dir);
            }
            catch (Exception ex)
            {
                Catch.Log("Checkpoint.Delete", ex);
                return "Delete failed: " + ex.Message;
            }
        }

        private static string ResolveCheckpointDir(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            if (!Directory.Exists(CheckpointsDir)) return null;
            // Exact name first, then a unique prefix match.
            string exact = Path.Combine(CheckpointsDir, name);
            if (Directory.Exists(exact)) return exact;
            var matches = Directory.GetDirectories(CheckpointsDir)
                .Where(d => Path.GetFileName(d).StartsWith(name, StringComparison.OrdinalIgnoreCase))
                .ToList();
            return matches.Count == 1 ? matches[0] : null;
        }

        private static void Prune()
        {
            try
            {
                if (!Directory.Exists(CheckpointsDir)) return;
                // Order by creation time (not name): two checkpoints created in the same
                // second would otherwise be pruned in arbitrary GUID order.
                var dirs = Directory.GetDirectories(CheckpointsDir)
                    .OrderByDescending(d => Directory.GetCreationTimeUtc(d))
                    .ToList();
                for (int i = MaxCheckpoints; i < dirs.Count; i++)
                {
                    try { Directory.Delete(dirs[i], recursive: true); }
                    catch (Exception ex) { Catch.Log("Checkpoint.Prune", ex); }
                }
            }
            catch (Exception ex) { Catch.Log("Checkpoint.Prune", ex); }
        }
    }
}
