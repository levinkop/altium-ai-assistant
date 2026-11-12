using System;
using System.Threading.Tasks;

namespace AI.Assistant
{
    /// <summary>
    /// Approval gate for destructive tool calls (deletes, moves, ECO batches, sdk_invoke).
    /// Policy comes from MCPApprovalMode: "off" (default) never asks, "ask" prompts the
    /// user via the registered requester (the WPF panel) and denies when no UI is present,
    /// "always-deny" refuses every destructive call. The in-panel agent and external MCP
    /// clients both go through this gate, so destructive operations are always visible.
    /// </summary>
    public static class ApprovalBroker
    {
        /// <summary>Wired by the panel UI: given a description, returns whether the user approved.</summary>
        public static Func<string, Task<bool>> Requester { get; set; }

        /// <summary>
        /// Safety net: if the registered requester never resolves (panel dispatcher busy,
        /// dialog thread wedged), the approval is treated as a denial instead of hanging
        /// the tool call (and its MCP request-gate slot) forever.
        /// </summary>
        private static readonly TimeSpan RequesterTimeout = TimeSpan.FromMinutes(5);

        public static bool IsEnabled
        {
            get
            {
                string mode = MCPSettings.ApprovalMode;
                return mode == "ask" || mode == "always-deny";
            }
        }

        /// <summary>
        /// Returns true when the tool call may proceed. Never throws; a failure to ask
        /// (no UI registered, dispatcher gone) is treated as a denial for safety.
        /// </summary>
        public static async Task<bool> ShouldApprove(string toolName, string arguments, string description = null)
        {
            try
            {
                string mode = MCPSettings.ApprovalMode;
                if (mode == "off") return true;
                if (mode == "always-deny") return false;

                Func<string, Task<bool>> requester = Requester;
                if (requester == null) return false;

                string prompt = description;
                if (string.IsNullOrEmpty(prompt))
                    prompt = toolName + "(" + arguments + ")";
                else
                    prompt += "\n" + toolName + "(" + arguments + ")";

                Task<bool> ask = requester(prompt);
                Task<bool> timeout = Task.Delay(RequesterTimeout).ContinueWith(_ => false);
                bool approved = await Task.WhenAny(ask, timeout) == ask
                    ? await ask
                    : false;
                if (!approved && !ask.IsCompleted)
                    ServerLog.Write("MCP", "approval for " + toolName + " timed out after " + RequesterTimeout.TotalSeconds + " s; denied by default");
                return approved;
            }
            catch (Exception ex)
            {
                Catch.Log("ApprovalBroker.ShouldApprove", ex);
                return false;
            }
        }
    }
}
