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
        public Func<Dictionary<string, object>, string> Handler { get; set; }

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
                Handler = (args) => SdkInvoker.Run(args)
            });

            SdkToolGenerator.RegisterAltiumHelperTools();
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
