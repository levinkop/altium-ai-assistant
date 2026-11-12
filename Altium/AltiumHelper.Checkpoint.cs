using System;

namespace AI.Assistant
{
    /// <summary>
    /// Design checkpoint tools: snapshot the current project (project file + documents)
    /// so the agent/user can roll back a bad change. checkpoint_restore is destructive
    /// and goes through the approval gate when MCPApprovalMode=ask.
    /// </summary>
    public static partial class AltiumHelper
    {
        /// <summary>Creates a snapshot of the current project files on disk.</summary>
        public static string CheckpointCreate()
        {
            return DesignCheckpoint.Create();
        }

        /// <summary>Lists stored project checkpoints (name, file count, project folder).</summary>
        public static string CheckpointList()
        {
            return DesignCheckpoint.List();
        }

        /// <summary>Restores a checkpoint over the project files (overwrites on disk).</summary>
        public static string CheckpointRestore(string name)
        {
            return DesignCheckpoint.Restore(name);
        }

        /// <summary>Deletes a stored checkpoint.</summary>
        public static string CheckpointDelete(string name)
        {
            return DesignCheckpoint.Delete(name);
        }
    }
}
