using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace AI.Assistant
{
    public class MCPTool
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public JObject InputSchema { get; set; }
        public Func<Dictionary<string, object>, string> Handler { get; set; }

        public JObject ToJson()
        {
            return new JObject
            {
                ["name"] = Name,
                ["description"] = Description,
                ["inputSchema"] = InputSchema ?? new JObject
                {
                    ["type"] = "object",
                    ["properties"] = new JObject(),
                    ["required"] = new JArray()
                }
            };
        }
    }

    public static class MCPToolRegistry
    {
        private static readonly Dictionary<string, MCPTool> _tools = new Dictionary<string, MCPTool>();

        static MCPToolRegistry()
        {
            RegisterTool(new MCPTool
            {
                Name = "get_board_info",
                Description = "Get information about the current PCB board (dimensions, layer count, component count)",
                InputSchema = new JObject
                {
                    ["type"] = "object",
                    ["properties"] = new JObject(),
                    ["required"] = new JArray()
                },
                Handler = (args) =>
                {
                    var boards = AltiumHelper.GetBoardInfo();
                    if (boards.Count == 0) return "No PCB board open";
                    return Newtonsoft.Json.JsonConvert.SerializeObject(boards, Newtonsoft.Json.Formatting.Indented);
                }
            });

            RegisterTool(new MCPTool
            {
                Name = "list_components",
                Description = "List all components on the current PCB board with their designator, position, layer and rotation",
                InputSchema = new JObject
                {
                    ["type"] = "object",
                    ["properties"] = new JObject(),
                    ["required"] = new JArray()
                },
                Handler = (args) =>
                {
                    var comps = AltiumHelper.ListComponents();
                    if (comps.Count == 0) return "No components found or no PCB board open";
                    return Newtonsoft.Json.JsonConvert.SerializeObject(comps, Newtonsoft.Json.Formatting.Indented);
                }
            });

            RegisterTool(new MCPTool
            {
                Name = "list_nets",
                Description = "List all nets on the current PCB board",
                InputSchema = new JObject
                {
                    ["type"] = "object",
                    ["properties"] = new JObject(),
                    ["required"] = new JArray()
                },
                Handler = (args) =>
                {
                    var nets = AltiumHelper.ListNets();
                    if (nets.Count == 0) return "No nets found or no PCB board open";
                    return Newtonsoft.Json.JsonConvert.SerializeObject(nets, Newtonsoft.Json.Formatting.Indented);
                }
            });

            RegisterTool(new MCPTool
            {
                Name = "list_layers",
                Description = "List all layers in the current PCB board",
                InputSchema = new JObject
                {
                    ["type"] = "object",
                    ["properties"] = new JObject(),
                    ["required"] = new JArray()
                },
                Handler = (args) =>
                {
                    var layers = AltiumHelper.ListLayers();
                    if (layers.Count == 0) return "No layers found or no PCB board open";
                    return Newtonsoft.Json.JsonConvert.SerializeObject(layers, Newtonsoft.Json.Formatting.Indented);
                }
            });

            RegisterTool(new MCPTool
            {
                Name = "get_project_info",
                Description = "Get current project and document information",
                InputSchema = new JObject
                {
                    ["type"] = "object",
                    ["properties"] = new JObject(),
                    ["required"] = new JArray()
                },
                Handler = (args) =>
                {
                    var info = new Dictionary<string, object>
                    {
                        ["Project"] = AltiumHelper.GetCurrentProjectName(),
                        ["ActiveDocument"] = AltiumHelper.GetCurrentDocumentName(),
                        ["PCBServerRunning"] = AltiumHelper.IsPcbServerRunning,
                        ["SchServerRunning"] = AltiumHelper.IsSchServerRunning
                    };
                    return Newtonsoft.Json.JsonConvert.SerializeObject(info, Newtonsoft.Json.Formatting.Indented);
                }
            });

            RegisterTool(new MCPTool
            {
                Name = "list_project_documents",
                Description = "List all documents in the current project",
                InputSchema = new JObject
                {
                    ["type"] = "object",
                    ["properties"] = new JObject(),
                    ["required"] = new JArray()
                },
                Handler = (args) =>
                {
                    var docs = AltiumHelper.GetProjectDocuments();
                    if (docs.Count == 0) return "No project documents found";
                    return Newtonsoft.Json.JsonConvert.SerializeObject(docs, Newtonsoft.Json.Formatting.Indented);
                }
            });

            RegisterTool(new MCPTool
            {
                Name = "select_components",
                Description = "Select components on the PCB board by designator or comment filter",
                InputSchema = new JObject
                {
                    ["type"] = "object",
                    ["properties"] = new JObject
                    {
                        ["filter"] = new JObject
                        {
                            ["type"] = "string",
                            ["description"] = "Filter text to match against component designators and comments (case-insensitive)"
                        }
                    },
                    ["required"] = new JArray()
                },
                Handler = (args) =>
                {
                    string filter = args.ContainsKey("filter") ? args["filter"]?.ToString() : "";
                    return AltiumHelper.SelectComponents(filter);
                }
            });

            RegisterTool(new MCPTool
            {
                Name = "clear_selection",
                Description = "Clear all selection on the PCB board",
                InputSchema = new JObject
                {
                    ["type"] = "object",
                    ["properties"] = new JObject(),
                    ["required"] = new JArray()
                },
                Handler = (args) => AltiumHelper.ClearSelection()
            });

            RegisterTool(new MCPTool
            {
                Name = "zoom_to_board",
                Description = "Zoom to fit the entire board in the PCB editor view",
                InputSchema = new JObject
                {
                    ["type"] = "object",
                    ["properties"] = new JObject(),
                    ["required"] = new JArray()
                },
                Handler = (args) => AltiumHelper.ZoomToBoard()
            });

            RegisterTool(new MCPTool
            {
                Name = "run_command",
                Description = "Execute any Altium Designer command by its ID",
                InputSchema = new JObject
                {
                    ["type"] = "object",
                    ["properties"] = new JObject
                    {
                        ["commandId"] = new JObject
                        {
                            ["type"] = "string",
                            ["description"] = "Altium command ID (e.g. 'PCB:Zoom', 'PCB:RunQuery')"
                        },
                        ["parameters"] = new JObject
                        {
                            ["type"] = "string",
                            ["description"] = "Optional command parameters (e.g. 'Action=Board')"
                        }
                    },
                    ["required"] = new JArray { "commandId" }
                },
                Handler = (args) =>
                {
                    string cmdId = args["commandId"]?.ToString();
                    string cmdParams = args.ContainsKey("parameters") ? args["parameters"]?.ToString() : "";
                    return AltiumHelper.RunCommand(cmdId, cmdParams);
                }
            });

            RegisterTool(new MCPTool
            {
                Name = "show_message",
                Description = "Show a message dialog in Altium Designer",
                InputSchema = new JObject
                {
                    ["type"] = "object",
                    ["properties"] = new JObject
                    {
                        ["message"] = new JObject
                        {
                            ["type"] = "string",
                            ["description"] = "Message text to display"
                        },
                        ["caption"] = new JObject
                        {
                            ["type"] = "string",
                            ["description"] = "Dialog caption (default: AI Assistant)"
                        }
                    },
                    ["required"] = new JArray { "message" }
                },
                Handler = (args) =>
                {
                    string msg = args["message"]?.ToString();
                    string caption = args.ContainsKey("caption") ? args["caption"]?.ToString() : "AI Assistant";
                    return AltiumHelper.ShowMessage(msg, caption);
                }
            });

            RegisterTool(new MCPTool
            {
                Name = "list_schematic_components",
                Description = "List all components from schematic documents in the current project",
                InputSchema = new JObject
                {
                    ["type"] = "object",
                    ["properties"] = new JObject(),
                    ["required"] = new JArray()
                },
                Handler = (args) =>
                {
                    var comps = AltiumHelper.ListSchematicComponents();
                    if (comps.Count == 0) return "No schematic components found";
                    return Newtonsoft.Json.JsonConvert.SerializeObject(comps, Newtonsoft.Json.Formatting.Indented);
                }
            });

            RegisterTool(new MCPTool
            {
                Name = "analyze_pcb",
                Description = "Analyze the current PCB board: component count, layer count, net count",
                InputSchema = new JObject
                {
                    ["type"] = "object",
                    ["properties"] = new JObject(),
                    ["required"] = new JArray()
                },
                Handler = (args) =>
                {
                    var info = AltiumHelper.GetBoardInfo();
                    if (info.Count == 0) return "No PCB board open.";
                    var board = info[0];
                    var nets = AltiumHelper.ListNets();
                    var layers = AltiumHelper.ListLayers();
                    board["NetCount"] = nets.Count;
                    board["LayerCount"] = layers.Count;
                    return Newtonsoft.Json.JsonConvert.SerializeObject(board, Newtonsoft.Json.Formatting.Indented);
                }
            });

            RegisterTool(new MCPTool
            {
                Name = "analyze_schematic",
                Description = "Analyze all schematic sheets: total component count per sheet",
                InputSchema = new JObject
                {
                    ["type"] = "object",
                    ["properties"] = new JObject(),
                    ["required"] = new JArray()
                },
                Handler = (args) =>
                {
                    int count = AltiumHelper.GetSchComponentCount();
                    return Newtonsoft.Json.JsonConvert.SerializeObject(new
                    {
                        success = true,
                        total_components = count
                    }, Newtonsoft.Json.Formatting.Indented);
                }
            });

            RegisterTool(new MCPTool
            {
                Name = "project_status",
                Description = "Get overall project status: name, document counts, component totals",
                InputSchema = new JObject
                {
                    ["type"] = "object",
                    ["properties"] = new JObject(),
                    ["required"] = new JArray()
                },
                Handler = (args) =>
                {
                    var summary = AltiumHelper.GetProjectSummary();
                    return Newtonsoft.Json.JsonConvert.SerializeObject(summary, Newtonsoft.Json.Formatting.Indented);
                }
            });

            RegisterTool(new MCPTool
            {
                Name = "list_components_pcb",
                Description = "List all PCB components with designator, position, layer, rotation",
                InputSchema = new JObject
                {
                    ["type"] = "object",
                    ["properties"] = new JObject(),
                    ["required"] = new JArray()
                },
                Handler = (args) =>
                {
                    var comps = AltiumHelper.ListComponents();
                    if (comps.Count == 0) return "No components found or no PCB board open.";
                    return Newtonsoft.Json.JsonConvert.SerializeObject(comps, Newtonsoft.Json.Formatting.Indented);
                }
            });

            RegisterTool(new MCPTool
            {
                Name = "list_components_sch",
                Description = "List all schematic components across all sheets with designator and lib reference",
                InputSchema = new JObject
                {
                    ["type"] = "object",
                    ["properties"] = new JObject(),
                    ["required"] = new JArray()
                },
                Handler = (args) =>
                {
                    var comps = AltiumHelper.ListSchematicComponents();
                    if (comps.Count == 0) return "No schematic components found or no project open.";
                    return Newtonsoft.Json.JsonConvert.SerializeObject(comps, Newtonsoft.Json.Formatting.Indented);
                }
            });

            RegisterTool(new MCPTool
            {
                Name = "get_mcp_status",
                Description = "Get MCP server connection status",
                InputSchema = new JObject
                {
                    ["type"] = "object",
                    ["properties"] = new JObject(),
                    ["required"] = new JArray()
                },
                Handler = (args) =>
                {
                    var status = new Dictionary<string, object>
                    {
                        ["server_running"] = MCPServer.Instance.IsRunning,
                        ["port"] = MCPServer.Instance.Port,
                        ["active_connections"] = MCPServer.Instance.ActiveConnections,
                        ["protocol_version"] = MCPSettings.ProtocolVersion,
                        ["server_version"] = MCPSettings.MCPVersion
                    };
                    return Newtonsoft.Json.JsonConvert.SerializeObject(status, Newtonsoft.Json.Formatting.Indented);
                }
            });
        }

        public static void RegisterTool(MCPTool tool)
        {
            _tools[tool.Name] = tool;
        }

        public static MCPTool GetTool(string name)
        {
            _tools.TryGetValue(name, out MCPTool tool);
            return tool;
        }

        public static List<MCPTool> GetAllTools()
        {
            return new List<MCPTool>(_tools.Values);
        }
    }
}
