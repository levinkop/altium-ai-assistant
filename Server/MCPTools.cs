using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace AI.Assistant
{
    /// <summary>
    /// Async tool handler with progress reporting. <paramref name="progress"/> receives
    /// (current, total, message); <paramref name="ct"/> cancels the in-flight call.
    /// Optional - most tools stay synchronous via <see cref="MCPTool.Handler"/>.
    /// </summary>
    public delegate Task<ToolResult> AsyncToolHandler(
        Dictionary<string, object> args,
        Func<int, int, string, Task> progress,
        CancellationToken ct);

    public class MCPTool
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public string Category { get; set; }
        public JObject InputSchema { get; set; }
        public Func<Dictionary<string, object>, ToolResult> Handler { get; set; }

        /// <summary>Optional async handler with progress reporting and cancellation.</summary>
        public AsyncToolHandler AsyncHandler { get; set; }

        /// <summary>
        /// When true, the call goes through the approval gate (MCPApprovalMode=ask).
        /// Set for tools that modify or delete design data (see the auto-registration
        /// and the manual eco_apply/sdk_invoke registrations).
        /// </summary>
        public bool RequiresApproval { get; set; }

        /// <summary>Human-friendly display name (MCP <c>Tool.title</c>); falls back to <see cref="Name"/>.</summary>
        public string Title { get; set; }

        /// <summary>
        /// Optional JSON Schema (2020-12) describing the tool's <c>structuredContent</c>
        /// (MCP <c>Tool.outputSchema</c>). When set, a result whose text parses as JSON
        /// is also returned as <c>structuredContent</c>.
        /// </summary>
        public JObject OutputSchema { get; set; }

        /// <summary>
        /// When true the tool is dispatched through the io.modelcontextprotocol/tasks
        /// extension (asynchronous polling) for clients that opt in. Used for tools that
        /// routinely run for more than a few seconds (crawls, batches, compiles).
        /// </summary>
        public bool RunAsTask { get; set; }

        /// <summary>
        /// In-panel agent result budget (characters). Tools that return large payloads
        /// (PDF pages, pin tables) can raise it so the model still sees the data.
        /// Defaults to the engine's global cap (4000).
        /// </summary>
        public int? MaxResultChars { get; set; }

        /// <summary>MCP tool annotations (title / readOnlyHint / destructiveHint / idempotentHint / openWorldHint).</summary>
        public JObject Annotations
        {
            get
            {
                bool readOnly = IsReadOnlyToolName(Name);
                var annotations = new JObject
                {
                    ["readOnlyHint"] = readOnly,
                    ["destructiveHint"] = !readOnly && IsDestructiveToolName(Name),
                    ["openWorldHint"] = Name != null && (Name.StartsWith("web_") || Name.StartsWith("docs_crawl"))
                };
                string title = DisplayTitle;
                if (!string.IsNullOrEmpty(title))
                    annotations["title"] = title;
                if (readOnly)
                    annotations["idempotentHint"] = true;
                return annotations;
            }
        }

        /// <summary>Display title: explicit <see cref="Title"/>, else a Title-Cased form of the tool name.</summary>
        public string DisplayTitle
        {
            get
            {
                if (!string.IsNullOrEmpty(Title)) return Title;
                if (string.IsNullOrEmpty(Name)) return null;
                var sb = new StringBuilder();
                foreach (string part in Name.Split('_'))
                {
                    if (part.Length == 0) continue;
                    if (sb.Length > 0) sb.Append(' ');
                    sb.Append(char.ToUpperInvariant(part[0]));
                    if (part.Length > 1) sb.Append(part.Substring(1));
                }
                return sb.ToString();
            }
        }

        /// <summary>True when the snake_case tool name reads like a read-only query.</summary>
        public static bool IsReadOnlyToolName(string n)
        {
            if (string.IsNullOrEmpty(n)) return false;
            string[] prefixes = { "get_", "list_", "show_pcb", "find_", "count_", "docs_search", "docs_ask", "docs_status",
                "web_search", "skill_", "memory_read", "bom_extract", "bom_validate", "bom_compare", "pcb_measure", "pcb_length",
                "pcb_net", "pcb_get", "pcb_list_", "pcb_component", "pcb_unrouted", "pcb_bom", "sch_get", "sch_list", "sch_find", "sch_pin",
                "cmp_db_query", "cmp_db_tables", "cmp_db_schema", "lib_info", "datasheet_", "design_health", "zoom_to_board",
                "start_", "self_test", "capabilities", "pcb_check", "pcb_capture", "pcb_get_layer", "checkpoint_list",
                "pcb_rule_coverage", "design_report_export", "pcb_net_length" };
            foreach (string p in prefixes)
                if (n.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>True when the snake_case tool name suggests it modifies or deletes design data.</summary>
        public static bool IsDestructiveToolName(string n)
        {
            if (string.IsNullOrEmpty(n)) return false;
            string[] markers = { "delete", "clear", "remove", "apply", "create", "move", "rotate", "flip",
                "add_", "set_", "route_", "repour", "save", "insert", "update", "write", "place", "cleanup",
                "prune", "run_command", "cmp_db_add", "memory_", "restore", "checkpoint_restore" };
            foreach (string m in markers)
                if (n.IndexOf(m, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        /// <summary>Compact single-line representation of tool arguments (for approval prompts).</summary>
        public static string FormatArguments(Dictionary<string, object> args)
        {
            if (args == null || args.Count == 0) return "{}";
            try
            {
                string json = JToken.FromObject(args).ToString(Newtonsoft.Json.Formatting.None);
                return json.Length <= 400 ? json : json.Substring(0, 397) + "...";
            }
            catch (Exception ex)
            {
                Catch.Log("MCPTool.FormatArguments", ex);
                return "{}";
            }
        }

        public JObject ToJson()
        {
            var inputSchema = InputSchema ?? new JObject
            {
                ["type"] = "object",
                ["properties"] = new JObject(),
                ["required"] = new JArray()
            };
            if (inputSchema["$schema"] == null)
                inputSchema["$schema"] = "https://json-schema.org/draft/2020-12/schema";

            var obj = new JObject
            {
                ["name"] = Name,
                ["title"] = DisplayTitle,
                ["description"] = Description,
                ["inputSchema"] = inputSchema
            };
            if (OutputSchema != null)
            {
                if (OutputSchema["$schema"] == null)
                    OutputSchema["$schema"] = "https://json-schema.org/draft/2020-12/schema";
                obj["outputSchema"] = OutputSchema;
            }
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
                Handler = (args) => ToolResult.From(SdkInvoker.Run(args)),
                RequiresApproval = true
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
                    "pcb_flip_component, pcb_add_track, pcb_add_via, pcb_add_polygon, pcb_delete_net_primitives, " +
                    "pcb_add_arc, pcb_add_fill, pcb_add_region, pcb_add_keepout, pcb_add_pad, pcb_set_pad, " +
                    "pcb_add_dimension, pcb_add_teardrops, pcb_delete_component, pcb_create_diff_pair, " +
                    "pcb_create_component_class, pcb_create_net_class, pcb_rule_create, pcb_rename_net, " +
                    "sch_add_text, sch_add_bus, sch_add_bus_entry, sch_add_sheet_symbol, sch_add_sheet_entry, " +
                    "sch_add_no_erc, sch_add_compile_mask, sch_add_parameter_set, sch_set_footprint, " +
                    "sch_set_sheet_size, sch_delete_object, sch_update_wire. " +
                    "Call capabilities_list to get the exact op list for this build. " +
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
                },
                RequiresApproval = true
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

        /// <summary>
        /// All registered tools in a deterministic (name-ordered) sequence, so clients can
        /// cache the list and LLM prompt caches stay stable across listings (2026-07-28).
        /// </summary>
        public static List<MCPTool> GetAllTools()
        {
            return _tools.Values.OrderBy(t => t.Name, StringComparer.Ordinal).ToList();
        }
    }
}
