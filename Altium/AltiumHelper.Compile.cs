using System;
using System.Collections.Generic;
using System.Reflection;
using DXP;
using EDP;

namespace AI.Assistant
{
    /// <summary>
    /// Project compilation and violation (ERC/DRC messages) access via EDP.IProject.
    /// </summary>
    public static partial class AltiumHelper
    {
        private static IProject GetEdpProject()
        {
            try
            {
                // Use the same fallback as GetCurrentProject(): after create_project the
                // workspace may still report "Free Documents" as the focused project even
                // though a real project is open; compiling "Free Documents" yields nothing.
                IDXPProject dxp = GetCurrentProject();
                if (dxp is IProject edp) return edp;

                var ws = DXP.GlobalVars.DXPWorkSpace as IWorkspace;
                if (ws == null) return null;
                return IWorkspaceHelper.DM_FocusedProject(ws);
            }
            catch (Exception ex) { LogCatch("GetEdpProject", ex); return null; }
        }

        /// <summary>
        /// Compiles the current project (electrical rules check) and returns the violation
        /// summary: total count plus the first violations with descriptions.
        /// </summary>
        public static string ProjectCompile(int maxViolations = 30)
        {
            IProject prj = GetEdpProject();
            if (prj == null) return "Error: no project is focused.";
            try
            {
                bool ok = prj.DM_Compile();
                string violations = CollectViolations(prj, maxViolations);
                if (!ok || violations.StartsWith("Error:", StringComparison.OrdinalIgnoreCase))
                    return "Error: compile did not complete successfully. " + violations;
                return "Compile succeeded. " + violations;
            }
            catch (Exception ex)
            {
                return "Error: compile failed: " + ex.Message;
            }
        }

        /// <summary>
        /// Returns violations from the last project compile without recompiling:
        /// count and the first violation descriptions.
        /// </summary>
        public static string ProjectGetViolations(int maxViolations = 50)
        {
            IProject prj = GetEdpProject();
            if (prj == null) return "Error: no project is focused.";
            return CollectViolations(prj, maxViolations);
        }

        private static string CollectViolations(IProject prj, int max)
        {
            try
            {
                int total = 0;
                try { total = prj.DM_ViolationCount(); } catch (Exception ex) { Catch.Log(ex); return "Error: could not read violation count: " + ex.Message; }
                var lines = new List<string>();
                for (int i = 0; i < total && lines.Count < max; i++)
                {
                    object v = null;
                    try { v = prj.Internal_DM_Violations(i); } catch (Exception ex) { Catch.Log(ex); }
                    if (v == null) continue;
                    lines.Add(DescribeViolation(v));
                }
                if (total == 0) return "No violations.";
                string head = "Violations: " + total + (total > lines.Count ? " (showing first " + lines.Count + ")" : "") + ".";
                return head + "\n" + string.Join("\n", lines);
            }
            catch (Exception ex)
            {
                return "Error: could not read violations: " + ex.Message;
            }
        }

        private static string DescribeViolation(object v)
        {
            foreach (string name in new[] { "GetState_DescriptionString", "GetState_Description", "GetState_ViolationDescription", "GetState_Message", "GetState_Text" })
            {
                try
                {
                    MethodInfo m = v.GetType().GetMethod(name);
                    if (m == null) continue;
                    object s = m.Invoke(v, null);
                    if (s != null && !string.IsNullOrWhiteSpace(s.ToString()))
                        return s.ToString();
                }
                catch (Exception ex) { Catch.Log(ex); }
            }
            try { return v.ToString(); } catch { return "(violation)"; }
        }
    }
}
