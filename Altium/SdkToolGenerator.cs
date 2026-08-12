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
                        ["CreateProject"] = "Create a new PCB project (.PrjPcb) on disk and open it in Altium. Returns the project full path. directory may be empty to use the Documents folder. Example: {\"projectName\": \"MyBoard\", \"directory\": \"C:\\\\Projects\"}.",
                        ["CreateSchematicSheet"] = "Create a new schematic sheet (.SchDoc) and open it. fullPath may be a full path, a bare file name, or empty - when no project is open the file is placed in Documents\\AI Projects. If the file already exists it is opened (never overwritten). Call after create_project when a project exists. Example: {\"fullPath\": \"C:\\\\Projects\\\\MyBoard\\\\Sheet1.SchDoc\"} or {\"fullPath\": \"Sheet1.SchDoc\"} or {}.",
                        ["CreatePcbDocument"] = "Create a new PCB document (.PcbDoc) and open it. fullPath may be a full path, a bare file name, or empty - when no project is open the file is placed in Documents\\AI Projects. If the file already exists it is opened (never overwritten). Example: {\"fullPath\": \"C:\\\\Projects\\\\MyBoard\\\\MyBoard.PcbDoc\"} or {}.",
                        ["CreatePcbLibrary"] = "Create a new PCB library (.PcbLib) and open it. fullPath may be a full path, a bare file name, or empty - when no project is open the file is placed in Documents\\AI Projects. If the file already exists it is opened (never overwritten). Example: {\"fullPath\": \"C:\\\\Projects\\\\MyBoard\\\\MyFootprints.PcbLib\"} or {\"fullPath\": \"MyFootprints.PcbLib\"} or {}.",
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
            ["PdfRead"] = 20000,
            ["DatasheetFetch"] = 20000,
            ["DatasheetPinTable"] = 16000,
            ["DatasheetPinParse"] = 16000,
            ["DocsCrawl"] = 20000,
            ["DocsAsk"] = 16000,
            ["WebFetch"] = 16000
        };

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
            ["Memory"] = "Agent",
            ["Skill"] = "Agent",
            ["Project"] = "Project",
            ["Compile"] = "Project",
            ["Document"] = "Document",
            ["Eco"] = "Design ECO",
            ["Ui"] = "UI"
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
                    MaxResultChars = LargeResultTools.TryGetValue(m.Name, out int budget) ? budget : (int?)null,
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
                : "Arguments: " + string.Join(", ", ps.Select(p => p.Name + " (" + JsonTypeName(p.ParameterType) + (IsOptional(p) ? ", optional, default " + (p.DefaultValue ?? "null") : "") + ")"));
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
                    ["description"] = p.Name + (IsOptional(p) ? " (optional, default " + (p.DefaultValue ?? "null") + ")" : "")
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
