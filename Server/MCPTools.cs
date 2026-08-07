using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace AI.Assistant
{
    public class MCPTool
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public string Category { get; set; }
        public JObject InputSchema { get; set; }
        public Func<Dictionary<string, object>, ToolResult> Handler { get; set; }

        /// <summary>
        /// In-panel agent result budget (characters). Tools that return large payloads
        /// (PDF pages, pin tables) can raise it so the model still sees the data.
        /// Defaults to the engine's global cap (4000).
        /// </summary>
        public int? MaxResultChars { get; set; }

        /// <summary>MCP tool annotations (readOnlyHint / destructiveHint) inferred from the name.</summary>
        public JObject Annotations
        {
            get
            {
                bool readOnly = IsReadOnlyName(Name);
                return new JObject
                {
                    ["readOnlyHint"] = readOnly,
                    ["destructiveHint"] = !readOnly && IsDestructiveName(Name),
                    ["openWorldHint"] = Name != null && (Name.StartsWith("web_") || Name.StartsWith("docs_crawl"))
                };
            }
        }

        private static bool IsReadOnlyName(string n)
        {
            if (string.IsNullOrEmpty(n)) return false;
            string[] prefixes = { "get_", "list_", "show_pcb", "find_", "count_", "docs_search", "docs_ask", "docs_status",
                "web_search", "skill_", "memory_read", "bom_extract", "bom_validate", "bom_compare", "pcb_measure", "pcb_length",
                "pcb_net", "pcb_get", "pcb_component", "pcb_unrouted", "pcb_bom", "sch_get", "sch_list", "sch_find", "sch_pin",
                "cmp_db_query", "cmp_db_tables", "cmp_db_schema", "lib_info", "datasheet_", "design_health", "zoom_to_board",
                "start_", "self_test", "capabilities" };
            foreach (string p in prefixes)
                if (n.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static bool IsDestructiveName(string n)
        {
            if (string.IsNullOrEmpty(n)) return false;
            string[] markers = { "delete", "clear", "remove", "apply", "create", "move", "rotate", "flip",
                "add_", "set_", "route_", "repour", "save", "insert", "update", "write", "place", "cleanup",
                "prune", "run_command", "cmp_db_add", "memory_" };
            foreach (string m in markers)
                if (n.IndexOf(m, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        public JObject ToJson()
        {
            var obj = new JObject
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
            if (!string.IsNullOrEmpty(Category))
                obj["category"] = Category;
            obj["annotations"] = Annotations;
            return obj;
        }
    }

    public static class MCPToolRegistry
    {
        private static readonly Dictionary<string, MCPTool> _tools = new Dictionary<string, MCPTool>();

        static MCPToolRegistry()
        {
            RegisterTool(new MCPTool
            {
                Name = "sdk_invoke",
                Description = "Execute ANY Altium.SDK call by name via reflection and return the result as JSON.\n\n" +
                    "Top-level arguments:\n" +
                    "- root: one of 'PCBServer', 'SchServer', 'Client', 'Workspace', 'Board', 'Project'\n" +
                    "- ref: id of an SDK object stored earlier (from a previous call's \"id\" or returned as __ref)\n" +
                    "- type: .NET type name (e.g. 'PCB.TObjectSet', 'DXP.Utils')\n" +
                    "- path: string or array of steps to navigate into the object. Each step is a property name (FileName -> GetState_FileName), a no-arg method name, or an object {\"method\":..., \"args\":[...]} / {\"property\":...} / {\"index\":N}\n" +
                    "- property: read a property by name (GetState_* / Internal_GetState_* auto-resolved)\n" +
                    "- call: {\"target\": <root|ref|type|object>, \"method\": \"Name\", \"args\": [...]} - invoke on the resolved object; with a type target use method \"ctor\" to construct an object, or any method for a static call\n" +
                    "- method / args: shortcut to invoke directly on the resolved object\n" +
                    "- id: store the result object under this id for follow-up calls\n" +
                    "- clearRefs: true - drop all stored references\n" +
                    "- listRefs: true - list stored reference ids\n\n" +
                    "Nested argument specs: an argument may be {\"$ref\":\"id\"} or {\"$call\":{\"target\":\"PCB.TObjectSet\",\"method\":\"ctor\",\"args\":[\"eComponentObject\"]}}.\n" +
                    "Enums are matched by member name (case-insensitive). Numbers convert to the parameter type.\n\n" +
                    "Results: primitives/enums/dates are returned as JSON; arrays and dictionaries are expanded (max 100 items); any other SDK object is stored as a reference and returned as {\"__type\":..., \"__ref\":\"<id>\", \"__value\":\"<ToString()>\"} for navigation in follow-up calls. Generic COM objects (System.__ComObject, e.g. raw DXP project/board objects) cannot be inspected and are returned as an informational note without a __ref - use a concrete SDK root/type or the dedicated helpers instead.\n\n" +
                    "Examples:\n" +
                    "  Board file name:               {\"root\":\"Board\",\"property\":\"FileName\"}\n" +
                    "  Create board iterator:         {\"root\":\"Board\",\"call\":{\"method\":\"BoardIterator_Create\"},\"id\":\"it\"}\n" +
                    "  Add component filter:          {\"ref\":\"it\",\"call\":{\"method\":\"AddFilter_ObjectSet\",\"args\":[{\"$call\":{\"target\":\"PCB.TObjectSet\",\"method\":\"ctor\",\"args\":[\"eComponentObject\"]}}]}}\n" +
                    "  Run a PCB command:             {\"call\":{\"target\":\"DXP.Utils\",\"method\":\"RunCommand\",\"args\":[\"PCB:Zoom\",\"Action=Board\"]}}\n" +
                    "  Zoom full board helper:        {\"call\":{\"target\":\"AI.Assistant.AltiumHelper\",\"method\":\"ZoomToBoard\"}}\n\n" +
                    "Ready-made helpers in AI.Assistant.AltiumHelper (prefer these for common tasks instead of low-level navigation):\n" +
                    "  GetBoardInfo() / ListComponents() / ListNets() / ListLayers() / GetProjectSummary()\n" +
                    "  SelectComponents(filter) / ClearSelection() / ZoomToBoard() / RunCommand(id, params) / ShowMessage(text, caption)\n" +
                    "  e.g. {\"call\":{\"target\":\"AI.Assistant.AltiumHelper\",\"method\":\"ZoomToBoard\"}}\n\n" +
                    "Note: calls are marshalled to Altium's main thread automatically. Modifications may need PCBServer.PreProcess/PostProcess and board.GraphicallyInvalidate().",
                InputSchema = new JObject
                {
                    ["type"] = "object",
                    ["properties"] = new JObject
                    {
                        ["root"] = new JObject { ["type"] = "string", ["description"] = "Root object: PCBServer, SchServer, Client, Workspace, Board, Project" },
                        ["ref"] = new JObject { ["type"] = "string", ["description"] = "Id of a previously stored SDK object" },
                        ["type"] = new JObject { ["type"] = "string", ["description"] = ".NET type name (e.g. PCB.TObjectSet, DXP.Utils)" },
                        ["path"] = new JObject { ["type"] = "array", ["description"] = "Navigation steps: property names or {\"method\":...,\"args\":[...]} / {\"property\":...} / {\"index\":N} objects" },
                        ["property"] = new JObject { ["type"] = "string", ["description"] = "Property name to read (GetState_*/Internal_GetState_* auto-resolved)" },
                        ["call"] = new JObject { ["type"] = "object", ["description"] = "Method invocation descriptor: {\"target\":..., \"method\":..., \"args\":[...]}" },
                        ["method"] = new JObject { ["type"] = "string", ["description"] = "Method name to invoke on the resolved object" },
                        ["args"] = new JObject { ["type"] = "array", ["description"] = "Arguments for the method" },
                        ["id"] = new JObject { ["type"] = "string", ["description"] = "Store the result object under this id for follow-up calls" },
                        ["clearRefs"] = new JObject { ["type"] = "boolean", ["description"] = "Drop all stored references" },
                        ["listRefs"] = new JObject { ["type"] = "boolean", ["description"] = "List stored reference ids" }
                    },
                    ["required"] = new JArray()
                },
                Handler = (args) => ToolResult.From(SdkInvoker.Run(args))
            });

            RegisterTool(new MCPTool
            {
                Name = "eco_apply",
                Description = "Apply a batch of design operations atomically (ECO). ops: JSON array of " +
                    "{\"op\": \"<op_name>\", ...params}. dry_run=true validates without modifying the design. " +
                    "stop_on_error=false continues after failures. Registered ops include sch_place_component, " +
                    "sch_add_wire, sch_add_net_label, sch_add_power_port, sch_add_port, sch_add_junction, " +
                    "sch_set_comment, sch_set_parameter, sch_set_designator, sch_move_component, " +
                    "sch_rotate_component, sch_delete_component, pcb_move_component, pcb_rotate_component, " +
                    "pcb_flip_component, pcb_add_track, pcb_add_via, pcb_add_polygon, pcb_delete_net_primitives. " +
                    "Prefer batching many edits into one eco_apply call instead of many single tool calls.",
                Category = "Design ECO",
                InputSchema = new JObject
                {
                    ["type"] = "object",
                    ["properties"] = new JObject
                    {
                        ["ops"] = new JObject { ["type"] = "string", ["description"] = "JSON array of op objects" },
                        ["dry_run"] = new JObject { ["type"] = "boolean", ["description"] = "Validate only, no modifications" },
                        ["stop_on_error"] = new JObject { ["type"] = "boolean", ["description"] = "Abort the batch on first error (default true)" }
                    },
                    ["required"] = new JArray("ops")
                },
                Handler = (args) =>
                {
                    string ops = args != null && args.ContainsKey("ops") ? args["ops"]?.ToString() : null;
                    bool dry = args != null && args.ContainsKey("dry_run") && IsTrue(args["dry_run"]);
                    bool stop = !(args != null && args.ContainsKey("stop_on_error")) || IsTrue(args["stop_on_error"]);
                    var list = AltiumHelper.ParseOps(ops);
                    if (list == null) return ToolResult.Failure("ops must be a JSON array of op objects.");
                    return ToolResult.From((string)MainThreadDispatcher.InvokeOrThrow(() => EcoEngine.ApplyBatch(list, dry, stop)));
                }
            });

            RegisterTool(new MCPTool
            {
                Name = "capabilities_list",
                Description = "Detected Altium environment: version, running servers, available features. " +
                    "Use to check which tool families are supported in this installation.",
                Category = "Project",
                InputSchema = new JObject { ["type"] = "object", ["properties"] = new JObject(), ["required"] = new JArray() },
                Handler = (args) =>
                {
                    return ToolResult.From((string)MainThreadDispatcher.InvokeOrThrow(() =>
                    {
                        var caps = CapabilityProbe.Snapshot();
                        caps["RegisteredTools"] = GetAllTools().Count;
                        caps["EcoOps"] = EcoEngine.OpNames();
                        return DesignJson.ToJson(caps);
                    }));
                }
            });

            SdkToolGenerator.RegisterAltiumHelperTools();
            SdkToolGenerator.RegisterClassTools(typeof(AgentSkills));
            SdkToolGenerator.RegisterClassTools(typeof(AgentMemory));
        }

        private static bool IsTrue(object v)
        {
            if (v is bool b) return b;
            bool parsed;
            return v != null && bool.TryParse(v.ToString(), out parsed) && parsed;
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
