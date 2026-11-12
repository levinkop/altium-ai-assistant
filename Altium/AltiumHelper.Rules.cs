using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using PCB;

namespace AI.Assistant
{
    /// <summary>
    /// Design rules and DRC tools: create clearance/width rules, enable/disable/delete
    /// rules, run batch DRC and read violations.
    /// </summary>
    public static partial class AltiumHelper
    {
        private static IPCB_Rule FindRule(IPCB_Board board, string name)
        {
            IPCB_Rule found = null;
            ForEachPcbObject(board, PCB.TObjectId.eRuleObject, "FindRule", prim =>
            {
                var rule = prim as IPCB_Rule;
                if (rule != null && string.Equals(SafeStr(() => rule.GetState_Name()), name, StringComparison.OrdinalIgnoreCase))
                {
                    found = rule;
                    return false;
                }
                return true;
            });
            return found;
        }

        /// <summary>
        /// Creates a clearance design rule. gap_mm: minimum clearance. scope1/scope2:
        /// query expressions, e.g. "All", "InNet('VCC')", "InNetClass('Power')".
        /// </summary>
        public static string PcbRuleCreateClearance(string name, double gap_mm, string scope1 = "All", string scope2 = "All")
        {
            if (string.IsNullOrWhiteSpace(name)) return "Error: name is required.";
            if (gap_mm <= 0) return "Error: gap_mm must be positive.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            if (FindRule(board, name) != null) return "Error: rule '" + name + "' already exists.";

            return WithPcbEdit(board, () =>
            {
                object srv = GetPcbServerObject();
                object ruleObj = ((IPCB_ServerInterface)srv).Internal_PCBRuleFactory((int)PCB.TRuleKind.eRule_Clearance);
                var rule = ruleObj as IPCB_ClearanceConstraint;
                if (rule == null) return "Error: could not create a clearance rule object.";
                rule.SetState_Name(name);
                rule.SetState_Scope1Expression(string.IsNullOrWhiteSpace(scope1) ? "All" : scope1);
                rule.SetState_Scope2Expression(string.IsNullOrWhiteSpace(scope2) ? "All" : scope2);
                rule.SetState_Gap(MMsToCoord(gap_mm));
                rule.SetState_DRCEnabled(true);
                board.AddPCBObject(rule);
                return "Created clearance rule '" + name + "' (gap " + gap_mm + " mm, " + scope1 + " vs " + scope2 + ").";
            });
        }

        /// <summary>
        /// Creates a routing width rule (min/preferred/max, mm). scope1: query, e.g. "All"
        /// or "InNet('VCC')".
        /// </summary>
        public static string PcbRuleCreateWidth(string name, double min_mm, double preferred_mm, double max_mm, string scope1 = "All")
        {
            if (string.IsNullOrWhiteSpace(name)) return "Error: name is required.";
            if (min_mm <= 0 || max_mm < min_mm || preferred_mm < min_mm || preferred_mm > max_mm)
                return "Error: require 0 < min <= preferred <= max (mm).";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            if (FindRule(board, name) != null) return "Error: rule '" + name + "' already exists.";

            return WithPcbEdit(board, () =>
            {
                object srv = GetPcbServerObject();
                object ruleObj = ((IPCB_ServerInterface)srv).Internal_PCBRuleFactory((int)PCB.TRuleKind.eRule_MaxMinWidth);
                var rule = ruleObj as IPCB_Rule;
                if (rule == null) return "Error: could not create a width rule object.";
                rule.SetState_Name(name);
                rule.SetState_Scope1Expression(string.IsNullOrWhiteSpace(scope1) ? "All" : scope1);
                rule.SetState_DRCEnabled(true);

                bool anySet = false;
                anySet |= TryInvokeInt(rule, new[] { "SetState_MinWidth", "SetState_MinLimit" }, MMsToCoord(min_mm));
                anySet |= TryInvokeInt(rule, new[] { "SetState_MaxWidth", "SetState_MaxLimit" }, MMsToCoord(max_mm));
                anySet |= TryInvokeInt(rule, new[] { "SetState_PreferredWidth", "SetState_FavoredWidth", "SetState_Width" }, MMsToCoord(preferred_mm));
                board.AddPCBObject(rule);
                return "Created width rule '" + name + "' (" + min_mm + "/" + preferred_mm + "/" + max_mm + " mm)"
                    + (anySet ? "." : " (warning: width values could not be set via this SDK version; set them in the GUI).");
            });
        }

        private static bool TryInvokeInt(object target, string[] names, int value)
        {
            foreach (string n in names)
            {
                try
                {
                    var m = target.GetType().GetMethod(n, new[] { typeof(int) });
                    if (m == null) continue;
                    m.Invoke(target, new object[] { value });
                    return true;
                }
                catch (Exception ex) { Catch.Log(ex); }
            }
            return false;
        }

        /// <summary>Resolves a PCB.TRuleKind enum member by name across SDK versions (first hit wins).</summary>
        private static int? ResolveRuleKind(params string[] memberNames)
        {
            foreach (string n in memberNames)
            {
                try
                {
                    object v = Enum.Parse(typeof(PCB.TRuleKind), n, ignoreCase: true);
                    return (int)v;
                }
                catch (Exception ex) { Catch.Log(ex); }
            }
            return null;
        }

        /// <summary>
        /// Creates a minimum annular-ring design rule (via/pad ring width). scope1: query,
        /// e.g. "All" or "InNet('VCC')". Available on Altium versions that expose the
        /// annular-ring rule kind; otherwise returns a clear error.
        /// </summary>
        public static string PcbRuleCreateAnnularRing(string name, double min_mm, string scope1 = "All")
        {
            if (string.IsNullOrWhiteSpace(name)) return "Error: name is required.";
            if (min_mm <= 0) return "Error: min_mm must be positive.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            if (FindRule(board, name) != null) return "Error: rule '" + name + "' already exists.";

            int? kind = ResolveRuleKind("eRule_MinimumAnnularRing", "eRule_AnnularWidth");
            if (kind == null)
                return "Error: the annular-ring rule kind is not available in this Altium version.";

            return WithPcbEdit(board, () =>
            {
                object srv = GetPcbServerObject();
                object ruleObj = ((IPCB_ServerInterface)srv).Internal_PCBRuleFactory(kind.Value);
                var rule = ruleObj as IPCB_Rule;
                if (rule == null) return "Error: could not create an annular-ring rule object.";
                rule.SetState_Name(name);
                rule.SetState_Scope1Expression(string.IsNullOrWhiteSpace(scope1) ? "All" : scope1);
                rule.SetState_DRCEnabled(true);
                bool set = TryInvokeInt(rule, new[] { "SetState_Minimum", "SetState_Width", "SetState_MinLimit" }, MMsToCoord(min_mm));
                board.AddPCBObject(rule);
                return "Created annular-ring rule '" + name + "' (min " + min_mm + " mm, " + scope1 + ")."
                    + (set ? "" : " (warning: the value could not be set via this SDK version; set it in the GUI).");
            });
        }

        /// <summary>
        /// Creates a solder-mask expansion design rule (how far the mask opening extends
        /// beyond the pad). expansion_mm: mask-to-pad expansion (typical 0.05-0.1 mm).
        /// Available on Altium versions that expose the solder-mask rule kind.
        /// </summary>
        public static string PcbRuleCreateMask(string name, double expansion_mm, string scope1 = "All")
        {
            if (string.IsNullOrWhiteSpace(name)) return "Error: name is required.";
            if (expansion_mm <= 0) return "Error: expansion_mm must be positive.";
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            if (FindRule(board, name) != null) return "Error: rule '" + name + "' already exists.";

            int? kind = ResolveRuleKind("eRule_SolderMaskExpansion");
            if (kind == null)
                return "Error: the solder-mask rule kind is not available in this Altium version.";

            return WithPcbEdit(board, () =>
            {
                object srv = GetPcbServerObject();
                object ruleObj = ((IPCB_ServerInterface)srv).Internal_PCBRuleFactory(kind.Value);
                var rule = ruleObj as IPCB_Rule;
                if (rule == null) return "Error: could not create a solder-mask rule object.";
                rule.SetState_Name(name);
                rule.SetState_Scope1Expression(string.IsNullOrWhiteSpace(scope1) ? "All" : scope1);
                rule.SetState_DRCEnabled(true);
                bool set = TryInvokeInt(rule, new[] { "SetState_Expansion", "SetState_Gap" }, MMsToCoord(expansion_mm));
                board.AddPCBObject(rule);
                return "Created solder-mask rule '" + name + "' (expansion " + expansion_mm + " mm, " + scope1 + ")."
                    + (set ? "" : " (warning: the value could not be set via this SDK version; set it in the GUI).");
            });
        }

        /// <summary>Enables or disables a design rule by name (DRC check flag).</summary>
        public static string PcbRuleSetEnabled(string name, bool enabled)
        {
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            IPCB_Rule rule = FindRule(board, name);
            if (rule == null) return "Error: rule '" + name + "' not found.";
            return WithPcbEdit(board, () =>
            {
                rule.SetState_DRCEnabled(enabled);
                return "Rule '" + name + "' DRC " + (enabled ? "enabled" : "disabled") + ".";
            });
        }

        /// <summary>Deletes a design rule by name.</summary>
        public static string PcbRuleDelete(string name)
        {
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;
            IPCB_Rule rule = FindRule(board, name);
            if (rule == null) return "Error: rule '" + name + "' not found.";
            return WithPcbEdit(board, () =>
            {
                board.RemovePCBObject(rule);
                return "Deleted rule '" + name + "'.";
            });
        }

        /// <summary>
        /// Runs a batch design rule check and returns the violation summary
        /// (count + first violations with coordinates).
        /// </summary>
        public static string PcbRunDrc(int maxViolations = 50)
        {
            IPCB_Board board = GetBoardOrOpen(out string err);
            if (board == null) return "Error: " + err;

            string reportPath = Path.Combine(MCPSettings.DocsDir, "..", "drc_report.html");
            try { reportPath = Path.GetFullPath(reportPath); } catch (Exception ex) { Catch.Log(ex); }

            bool ok = false;
            try { ok = board.RunBatchDesignRuleCheck(reportPath, 0, false, false); }
            catch (Exception ex) { return "Error: batch DRC failed: " + ex.Message; }

            var violations = CollectDrcViolations(board, maxViolations, out int total);
            var sb = new StringBuilder();
            sb.Append("DRC ").Append(ok ? "completed" : "finished (check report)");
            sb.Append(". Violations: ").Append(total).Append(".");
            if (violations.Count > 0)
            {
                sb.AppendLine();
                foreach (string v in violations) sb.AppendLine(v);
            }
            if (File.Exists(reportPath)) sb.Append(" Report: ").Append(reportPath);
            return sb.ToString();
        }

        /// <summary>Lists current DRC violations (from the last batch/online DRC run).</summary>
        public static List<Dictionary<string, object>> PcbListViolations(int maxViolations = 100)
        {
            IPCB_Board board = GetCurrentBoard();
            var result = new List<Dictionary<string, object>>();
            if (board == null) return result;
            int count = 0;
            ForEachPcbObject(board, PCB.TObjectId.eViolationObject, "PcbListViolations", prim =>
            {
                if (count++ >= maxViolations) return false;
                result.Add(new Dictionary<string, object>
                {
                    ["Description"] = SafeStr(() => prim.GetState_DescriptorString()),
                    ["Detail"] = SafeStr(() => prim.GetState_DetailString())
                });
                return true;
            });
            return result;
        }

        private static List<string> CollectDrcViolations(IPCB_Board board, int max, out int total)
        {
            var lines = new List<string>();
            int count = 0;
            ForEachPcbObject(board, PCB.TObjectId.eViolationObject, "CollectDrcViolations", prim =>
            {
                count++;
                if (lines.Count < max)
                {
                    string d = SafeStr(() => prim.GetState_DescriptorString());
                    if (!string.IsNullOrEmpty(d)) lines.Add(d);
                }
                return true;
            });
            total = count;
            return lines;
        }
    }
}
