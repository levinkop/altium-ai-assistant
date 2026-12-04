using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json.Linq;

namespace AI.Assistant
{
    /// <summary>
    /// Auto-generates MCP tools from public static methods of a class (reflection).
    /// Tool name = snake_case(method name). Parameters must be JSON-friendly:
    /// string/bool/number/enum, string[], Dictionary&lt;string,object&gt;, JObject.
    /// Descriptions come from the Hints dictionaries (core + ToolHints partial).
    /// </summary>
    public static partial class SdkToolGenerator
    {
        private const int MaxParameters = 12;

        private static readonly HashSet<Type> SimpleTypes = new HashSet<Type>
        {
            typeof(string), typeof(bool),
            typeof(int), typeof(long), typeof(short), typeof(byte),
            typeof(double), typeof(float), typeof(decimal)
        };

        private static Dictionary<string, string> _hints;
        private static Dictionary<string, string> Hints
        {
            get
            {
                if (_hints == null)
                {
                    _hints = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["GetBoardInfo"] = "Current PCB board: file name, component count, dimensions in mm/mils. No arguments. Use to confirm a board is open before PCB work.",
                        ["ListComponents"] = "All PCB components: designator, comment, X/Y (mm), layer, rotation, description. No arguments. Use to find designators before show_pcb_component/pcb_move_component.",
                        ["ListNets"] = "All net names on the current PCB. No arguments.",
                        ["ListLayers"] = "All layer names of the current PCB layer stack. No arguments.",
                        ["ShowPcbComponent"] = "Find a component by designator and select + zoom to it on the PCB board (opens the board automatically). Example: {\"designator\": \"R1\"}.",
                        ["SelectComponents"] = "Select PCB components whose designator or comment contains the filter substring (empty = select all). Example: {\"query\": \"STM32\"}.",
                        ["ClearSelection"] = "Clear all selection on the PCB. No arguments.",
                        ["ZoomToBoard"] = "Zoom to fit the whole PCB board. No arguments.",
                        ["GetProjectSummary"] = "Project status: name, document counts, schematic/PCB component totals, server states. No arguments. Use first when the user asks about the project.",
                        ["GetProjectDocuments"] = "List project documents: name, full path, kind (PCB/SCH/SCHLIB/...), is open. No arguments. ALWAYS call this (and get_current_project_name) before creating, opening or saving files to learn real names and paths - never invent them.",
                        ["GetSchematicSheetCount"] = "Count schematic sheets in the current project. No arguments.",
                        ["RunCommand"] = "Execute any Altium Designer command by its ID. Example: {\"cmdId\": \"PCB:Zoom\", \"cmdParams\": \"Action=Board\"}. Prefer dedicated tools over raw commands.",
                        ["ShowMessage"] = "Show a message dialog in Altium Designer. Example: {\"text\": \"Done\", \"caption\": \"AI Assistant\"}.",
                        ["GetCurrentProjectName"] = "Full path of the focused project file (or '(no project)'). No arguments. Use before create_* to avoid inventing a project path.",
                        ["GetCurrentDocumentName"] = "Full path of the focused document (or '(no document)'). No arguments.",
                        ["StartPcbServer"] = "Start the PCB server (needed before PCB access). No arguments. Normally not needed - other tools start it automatically.",
                        ["StartSchServer"] = "Start the schematic server (needed before SCH access). No arguments. Normally not needed - other tools start it automatically.",
                        ["GetProjectPcbDocumentPath"] = "Full path of the first PCB document in the current project, or null if the project has no PCB. No arguments.",
                        ["OpenDocument"] = "Open any project document by full path and bring it to front (kind auto-detected from extension). Only use a full path returned by get_project_documents - invented paths fail. Example: {\"documentPath\": \"C:\\\\MyProj\\\\Sheet1.SchDoc\"}.",
                        ["OpenPcbDocument"] = "Find the first PCB document of the current project and open it (call before PCB operations if no board is open). No arguments.",
                        ["CreateProject"] = "Create and focus a saved PCB project. projectName is a file name; directory is its actual containing directory (empty uses Documents\\AI Projects). Prefer a dedicated directory per project. Returns the full path; verify with get_project_summary.",
                        ["CreateSchematicSheet"] = "Create or open a schematic in the selected saved project, register it in that same project and save project membership. Relative fullPath is relative to the project folder; empty uses Sheet1.SchDoc. Existing files are never overwritten. Verify exact path and disk status with get_project_documents.",
                        ["CreatePcbDocument"] = "Create or open a PCB in the selected saved project, register it in that same project and save project membership. Relative fullPath is relative to the project folder; empty uses PCB1.PcbDoc. Existing files are never overwritten. Verify exact path and disk status with get_project_documents.",
                        ["CreatePcbLibrary"] = "Create/open a PCB library FILE (.PcbLib). This does not create a named footprint; a new file initially displays the empty PCBComponent_1 placeholder. Use pcb_lib_create_footprint for a named standard footprint, or pcb_lib_add_pads for custom geometry. If the file already exists it is opened without modification; use pcb_lib_open_footprint to select an existing target. fullPath may be a full path, bare file name or empty; without a project the default directory is Documents\\AI Projects.",
                        ["SaveDocument"] = "Save the currently focused document. Optional fullPath saves it (as) to that exact path, e.g. inside the project folder. Example: {\"fullPath\": \"C:\\\\MyProj\\\\Sheet1.SchDoc\"} or {} to just save."
                    };
                    AddToolHints(_hints);
                }
                return _hints;
            }
        }

        static partial void AddToolHints(Dictionary<string, string> hints);

        /// <summary>Tools whose results routinely exceed the engine's 4000-char cap; raise the agent budget.</summary>
        private static readonly Dictionary<string, int> LargeResultTools = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["SkillRead"] = 64000,
            ["PcbLibGetFootprint"] = 64000,
            ["PdfRead"] = 20000,
            ["PdfFindText"] = 24000,
            ["DatasheetFetch"] = 20000,
            ["DatasheetPinTable"] = 16000,
            ["DatasheetPinParse"] = 16000,
            ["DocsCrawl"] = 20000,
            ["DocsAsk"] = 16000,
            ["WebFetch"] = 16000,
            ["PcbNetConnections"] = 16000,
            ["PcbGetComponentPins"] = 16000,
            ["PcbCheckPlacement"] = 12000,
            ["PcbCheckOrientation"] = 12000,
            ["PcbGetLayerVisibility"] = 12000,
            ["PcbRulesExport"] = 16000,
            ["PcbGetLayerStack"] = 8000,
            ["SchListWires"] = 20000,
            ["SchGetComponent"] = 16000,
            ["SchLibGetSymbol"] = 16000
        };

        /// <summary>
        /// Methods that routinely take more than a few seconds and can be dispatched
        /// through the io.modelcontextprotocol/tasks extension when the client opts in.
        /// </summary>
        private static readonly HashSet<string> TaskPreferredMethods = new HashSet<string>(StringComparer.Ordinal)
        {
            "ProjectCompile", "PcbRunDrc", "PcbCheckSilkscreen", "PcbCheckPlacement", "PcbCheckOrientation",
            "DesignHealthReport", "DocsCrawl", "DocsAsk", "DesignReportExport", "RouteFanout", "RouteCleanup",
            "PcbExportOutputs", "OutjobGenerate", "PcbExportStep", "SaveAllDocuments", "PcbRulesExport",
            "PcbPlaceComponent"
        };

        /// <summary>Methods whose payload is a JSON object (advertised as an outputSchema hint).</summary>
        private static readonly HashSet<string> ObjectOutputMethods = new HashSet<string>(StringComparer.Ordinal)
        {
            "GetBoardInfo", "GetProjectSummary", "PcbGetLayerVisibility", "DesignHealthReport",
            "PcbUnroutedSummary", "PcbLengthReport", "BomValidate", "BomCompare"
        };

        /// <summary>Methods whose payload is a JSON array (advertised as an outputSchema hint).</summary>
        private static readonly HashSet<string> ArrayOutputMethods = new HashSet<string>(StringComparer.Ordinal)
        {
            "ListComponents", "ListNets", "ListLayers", "GetProjectDocuments", "PcbListUnrouted"
        };

        /// <summary>Output schema (JSON Schema 2020-12) hint for tools with structured JSON payloads.</summary>
        private static JObject BuildOutputSchema(string methodName)
        {
            if (ObjectOutputMethods.Contains(methodName)) return new JObject { ["type"] = "object" };
            if (ArrayOutputMethods.Contains(methodName)) return new JObject { ["type"] = "array" };
            return null;
        }

        private static readonly Dictionary<string, string> Categories = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["SchLib"] = "Libraries",
            ["PcbLib"] = "Libraries",
            ["Lib"] = "Libraries",
            ["Footprint"] = "Libraries",
            ["Sch"] = "Schematic",
            ["Pcb"] = "PCB",
            ["Route"] = "Routing",
            ["Rule"] = "Rules/DRC",
            ["Drc"] = "Rules/DRC",
            ["Bom"] = "BOM",
            ["CmpDb"] = "Components DB",
            ["Docs"] = "Documentation",
            ["Web"] = "Web",
            ["Datasheet"] = "Datasheets",
            ["Pdf"] = "Datasheets",
            ["PdfRead"] = "Documents",
            ["PdfFindText"] = "Documents",
            ["Memory"] = "Agent",
            ["Skill"] = "Agent",
            ["Project"] = "Project",
            ["Compile"] = "Project",
            ["Document"] = "Document",
            ["Eco"] = "Design ECO",
            ["Ui"] = "UI",
            // Longer keys win over the short ones above (resolved by length, first match).
            ["Checkpoint"] = "Checkpoints",
            ["DesignHealthReport"] = "QA",
            ["DesignReportExport"] = "QA",
            ["BomExtractVariant"] = "BOM",
            ["PcbRunDrc"] = "Rules/DRC",
            ["PcbListViolations"] = "Rules/DRC",
            ["PcbRuleCreate"] = "Rules/DRC",
            ["PcbRuleGet"] = "Rules/DRC",
            ["PcbRuleSetScopes"] = "Rules/DRC",
            ["PcbRulesExport"] = "Rules/DRC",
            ["PcbCreateComponentClass"] = "Classes",
            ["PcbCreateDiffPair"] = "Classes",
            ["PcbAddToClass"] = "Classes",
            ["PcbRemoveFromClass"] = "Classes",
            ["PcbDeleteClass"] = "Classes",
            ["PcbDeleteDiffPair"] = "Classes",
            ["PcbClassMembers"] = "Classes",
            ["PcbGetLayerStack"] = "Stackup",
            ["PcbAddLayer"] = "Stackup",
            ["PcbRemoveLayer"] = "Stackup",
            ["PcbSetLayerProperty"] = "Stackup",
            ["PcbSetDielectric"] = "Stackup",
            ["PcbSetInternalPlaneNet"] = "Stackup",
            ["PcbAddLayerPair"] = "Stackup",
            ["PcbSetStackStyle"] = "Stackup",
            ["Outjob"] = "Outputs",
            ["Variant"] = "Variants",
            ["ProjectAddVariant"] = "Variants",
            ["ProjectListVariants"] = "Variants",
            ["ProjectSetVariant"] = "Variants",
            ["ProjectDeleteVariant"] = "Variants",
            ["PlaceComponents"] = "PCB",
            ["GetBoardInfo"] = "PCB",
            ["ListComponents"] = "PCB",
            ["ListNets"] = "PCB",
            ["ListLayers"] = "PCB",
            ["SelectComponents"] = "PCB",
            ["ClearSelection"] = "PCB",
            ["ZoomToBoard"] = "PCB",
            ["ShowPcbComponent"] = "PCB",
            ["ShowMessage"] = "UI",
            ["RunCommand"] = "UI",
            ["StartPcbServer"] = "PCB",
            ["StartSchServer"] = "Schematic",
            ["CreateSchematicSheet"] = "Schematic",
            ["CreatePcbDocument"] = "PCB",
            ["CreatePcbLibrary"] = "Libraries",
            ["CreateProject"] = "Project",
            ["GetCurrentProjectName"] = "Project",
            ["GetProjectSummary"] = "Project",
            ["GetProjectDocuments"] = "Document",
            ["GetProjectPcbDocumentPath"] = "Document",
            ["GetCurrentDocumentName"] = "Document",
            ["OpenDocument"] = "Document",
            ["OpenPcbDocument"] = "Document",
            ["SaveDocument"] = "Document",
            ["SaveAllDocuments"] = "Document",
            ["CloseDocument"] = "Document",
            ["ProjectAddDocument"] = "Document",
            ["ProjectRemoveDocument"] = "Document",
            ["ProjectSetParameter"] = "Project",
            ["ProjectGetParameters"] = "Project"
        };

        /// <summary>Registers every public static method of <typeparamref name="T"/> as an MCP tool.</summary>
        public static void RegisterClassTools<T>() { RegisterClassTools(typeof(T)); }

        /// <summary>Registers every public static method of <paramref name="type"/> as an MCP tool.</summary>
        public static void RegisterClassTools(Type type)
        {
            foreach (MethodInfo m in type.GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (m.IsSpecialName) continue;
                if (m.DeclaringType != type) continue;
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length > MaxParameters) continue;
                if (ps.Any(p => p.ParameterType.IsByRef || !IsSimple(p.ParameterType)))
                    continue;
                if (!IsSerializableReturnType(m.ReturnType))
                    continue;

                MCPToolRegistry.RegisterTool(new MCPTool
                {
                    Name = ToSnake(m.Name),
                    Description = BuildDescription(m, ps),
                    Category = ResolveCategory(m.Name),
                    InputSchema = BuildSchema(ps),
                    OutputSchema = BuildOutputSchema(m.Name),
                    RunAsTask = TaskPreferredMethods.Contains(m.Name),
                    MaxResultChars = LargeResultTools.TryGetValue(m.Name, out int budget) ? budget : (int?)null,
                    RequiresApproval = IsHighRiskTool(ToSnake(m.Name)),
                    Handler = (args) => ToolResult.From(InvokeHelper(m, ps, args))
                });
            }
        }

        /// <summary>Legacy entry point: registers all AltiumHelper facade tools.</summary>
        public static void RegisterAltiumHelperTools()
        {
            RegisterClassTools(typeof(AltiumHelper));
        }

        private static string ResolveCategory(string methodName)
        {
            foreach (var kvp in Categories.OrderByDescending(k => k.Key.Length))
                if (methodName.StartsWith(kvp.Key, StringComparison.OrdinalIgnoreCase) ||
                    methodName.IndexOf(kvp.Key, StringComparison.OrdinalIgnoreCase) >= 0)
                    return kvp.Value;
            return "Altium";
        }

        /// <summary>
        /// High-risk auto-registered tools go through the approval gate when
        /// MCPApprovalMode=ask. These are bulk/destructive operations the user would
        /// want to confirm (deletes, repours, ECO imports, database writes, restores).
        /// Iterative single-object edits (add/set/place/move) stay un-gated.
        /// </summary>
        private static bool IsHighRiskTool(string snakeName)
        {
            if (string.IsNullOrEmpty(snakeName)) return false;
            string[] markers =
            {
                "delete", "clear", "remove", "repour", "cleanup", "prune",
                "apply_eco", "update_from_schematic", "checkpoint_restore",
                "cmp_db_add", "cmp_db_update", "cmp_db_delete"
            };
            foreach (string m in markers)
                if (snakeName.IndexOf(m, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static string InvokeHelper(MethodInfo m, ParameterInfo[] ps, Dictionary<string, object> args)
        {
            var callArgs = new List<object>();
            foreach (ParameterInfo p in ps)
            {
                if (args != null && args.ContainsKey(p.Name) && args[p.Name] != null)
                {
                    callArgs.Add(args[p.Name]);
                }
                else if (p.HasDefaultValue)
                {
                    callArgs.Add(p.DefaultValue);
                }
                else if (IsOptional(p))
                {
                    callArgs.Add(p.ParameterType == typeof(string) ? "" : null);
                }
                else
                {
                    return "Error: missing required argument '" + p.Name + "' for " + m.Name;
                }
            }

            var payload = new Dictionary<string, object>
            {
                ["call"] = new Dictionary<string, object>
                {
                    ["target"] = m.DeclaringType.FullName,
                    ["method"] = m.Name,
                    ["args"] = callArgs
                }
            };
            return SdkInvoker.Run(payload);
        }

        private static string BuildDescription(MethodInfo m, ParameterInfo[] ps)
        {
            string baseText = Hints.TryGetValue(m.Name, out string hint) ? hint : "Altium.SDK helper.";
            string args = ps.Length == 0
                ? "No arguments."
                : "Arguments: " + string.Join(", ", ps.Select(p => p.Name + " (" + JsonTypeName(p.ParameterType) + (IsOptional(p) ? ", optional, default " + FormatDefault(p) : "") + ")"));
            return $"{baseText} Calls {m.DeclaringType.Name}.{m.Name}(). {args}";
        }

        private static JObject BuildSchema(ParameterInfo[] ps)
        {
            var props = new JObject();
            var required = new JArray();
            foreach (ParameterInfo p in ps)
            {
                props[p.Name] = new JObject
                {
                    ["type"] = JsonTypeName(p.ParameterType),
                    ["description"] = p.Name + (IsOptional(p) ? " (optional, default " + FormatDefault(p) + ")" : "")
                };
                if (!IsOptional(p))
                    required.Add(p.Name);
            }
            return new JObject
            {
                ["type"] = "object",
                ["properties"] = props,
                ["required"] = required
            };
        }

        /// <summary>
        /// Renders a parameter default for the tool schema. Handles the [Optional] attribute
        /// without a CLR default (DefaultValue is DBNull) and formats numbers culture-
        /// invariantly so "0.25" stays "0.25" for LLMs in comma-decimal locales.
        /// </summary>
        private static string FormatDefault(ParameterInfo p)
        {
            if (!p.HasDefaultValue || p.DefaultValue == null || p.DefaultValue is DBNull)
                return "null";
            if (p.DefaultValue is double d) return d.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (p.DefaultValue is float f) return f.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (p.DefaultValue is decimal dec) return dec.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (p.DefaultValue is bool b) return b ? "true" : "false";
            if (p.DefaultValue is string s) return "\"" + s + "\"";
            if (p.DefaultValue is Enum) return p.DefaultValue.ToString();
            return Convert.ToString(p.DefaultValue, System.Globalization.CultureInfo.InvariantCulture);
        }

        private static bool IsOptional(ParameterInfo p)
        {
            return p.HasDefaultValue || p.IsDefined(typeof(System.Runtime.InteropServices.OptionalAttribute), false);
        }

        private static bool IsSimple(Type t)
        {
            return SimpleTypes.Contains(t) || t.IsEnum
                || t == typeof(string[])
                || t == typeof(List<object>)
                || t == typeof(Dictionary<string, object>)
                || t == typeof(JObject);
        }

        private static bool IsSerializableReturnType(Type t)
        {
            if (t == typeof(void) || t == typeof(string) || t == typeof(bool))
                return true;
            if (t.IsEnum)
                return true;
            if (t.IsPrimitive || t == typeof(decimal))
                return true;
            return t == typeof(Dictionary<string, object>)
                || t == typeof(List<Dictionary<string, object>>)
                || t == typeof(List<string>);
        }

        private static string JsonTypeName(Type t)
        {
            if (t == typeof(bool)) return "boolean";
            if (t == typeof(string) || t.IsEnum) return "string";
            if (t == typeof(int) || t == typeof(long) || t == typeof(short) ||
                t == typeof(double) || t == typeof(float) || t == typeof(decimal)) return "number";
            if (t == typeof(string[]) || t == typeof(List<object>)) return "array";
            if (t == typeof(Dictionary<string, object>) || t == typeof(JObject)) return "object";
            return "string";
        }

        private static string ToSnake(string name)
        {
            if (name == "SchAddNoERC") return "sch_add_no_erc";
            var sb = new StringBuilder(name.Length + 4);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (char.IsUpper(c))
                {
                    if (i > 0) sb.Append('_');
                    sb.Append(char.ToLowerInvariant(c));
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }
    }
}
