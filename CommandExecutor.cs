using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AI.Assistant
{
    public static class CommandExecutor
    {
        public const string UnknownCommandMessage = "Unknown command. Type 'help' for available commands. For AI, type 'ai: <prompt>'.";

        public static async Task ExecuteAsync(string cmd, Func<string, Task> output, CancellationToken ct)
        {
            string text = (cmd ?? "").Trim();
            string lower = text.ToLowerInvariant();

            if (lower.StartsWith("ai:") || lower.StartsWith("agent:"))
            {
                string prompt = text.Substring(text.IndexOf(':') + 1).Trim();
                await AgentManager.Instance.RunAgentAsync(prompt, output, ct);
                return;
            }

            string result = Execute(cmd);
            if (result == UnknownCommandMessage)
            {
                await AgentManager.Instance.RunAgentAsync(text, output, ct);
                return;
            }
            await output(result);
        }

        public static string Execute(string cmd)
        {
            switch (cmd.ToLowerInvariant())
            {
                case "analyze_pcb":
                    var boardInfo = AltiumHelper.GetBoardInfo();
                    if (boardInfo.Count == 0) return "No PCB board open.";
                    var nets = AltiumHelper.ListNets();
                    var layers = AltiumHelper.ListLayers();
                    return $"Board: {boardInfo[0]["BoardName"]}\nComponents: {boardInfo[0]["ComponentCount"]}\nNets: {nets.Count}\nLayers: {layers.Count}";

                case "analyze_schematic":
                    int schCount = AltiumHelper.GetSchComponentCount();
                    return schCount == 0 ? "No schematic components found." : $"Schematic components: {schCount}";

                case "project_status":
                    var summary = AltiumHelper.GetProjectSummary();
                    return string.Join("\n", summary);

                case "list_components_pcb":
                    var comps = AltiumHelper.ListComponents();
                    if (comps.Count == 0) return "No components found.";
                    return string.Join("\n", comps.Select(c => $"{c["Designator"]}  X={c["X"]}  Y={c["Y"]}"));

                case "list_components_sch":
                    var schComps = AltiumHelper.ListSchematicComponents();
                    if (schComps.Count == 0) return "No schematic components found.";
                    return string.Join("\n", schComps.Select(c => $"{c["Designator"]}  {c["LibReference"]}"));

                case "get_board_info":
                    var info = AltiumHelper.GetBoardInfo();
                    return info.Count == 0 ? "No PCB board open." : Newtonsoft.Json.JsonConvert.SerializeObject(info, Newtonsoft.Json.Formatting.Indented);

                case "list_nets":
                    var netList = AltiumHelper.ListNets();
                    return netList.Count == 0 ? "No nets found." : string.Join("\n", netList.Select(n => n["Name"]));

                case "list_layers":
                    var layerList = AltiumHelper.ListLayers();
                    return layerList.Count == 0 ? "No layers found." : string.Join("\n", layerList.Select(l => l["Name"]));

                case "help":
                    return "Commands:\n  analyze_pcb, analyze_schematic, project_status\n  list_components_pcb, list_components_sch\n  get_board_info, list_nets, list_layers\n  clear, help, mcp:start, mcp:stop, mcp:status\nAI:\n  ai: <prompt>  (or just type a natural-language request)";

                case "mcp:status":
                    return MCPServer.Instance.IsRunning
                        ? $"Server running on :{MCPServer.Instance.Port} | {MCPServer.Instance.ActiveConnections} clients"
                        : "Server stopped";

                case "mcp:start":
                    if (MCPServer.Instance.IsRunning) return "Server already running.";
                    MCPServer.Instance.Initialize();
                    MCPServer.Instance.Start();
                    return $"Server started on :{MCPServer.Instance.Port}";

                case "mcp:stop":
                    if (!MCPServer.Instance.IsRunning) return "Server not running.";
                    MCPServer.Instance.Stop();
                    return "Server stopped.";

                default:
                    return UnknownCommandMessage;
            }
        }
    }
}
