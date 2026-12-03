using System;
using System.Threading;
using System.Threading.Tasks;
using AI.Assistant.Controls;

namespace AI.Assistant
{
    public static class CommandExecutor
    {
        public static async Task ExecuteAsync(string cmd, Func<string, Task> output, CancellationToken ct)
        {
            string text = (cmd ?? "").Trim();
            if (text.Length == 0) return;

            string lower = text.ToLowerInvariant();
            if (lower.StartsWith("ai:") || lower.StartsWith("agent:"))
                text = text.Substring(text.IndexOf(':') + 1).Trim();
            if (text.Length == 0)
            {
                await output(AgentOutput.Info + "Type a request after 'ai:' (e.g. \"ai: list the nets\").");
                return;
            }

            await App.Agents.RunAgentAsync(text, output, ct);
        }
    }
}
