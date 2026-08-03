using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json.Linq;

namespace AI.Assistant
{
    public static class SdkToolGenerator
    {
        private static readonly HashSet<Type> SimpleTypes = new HashSet<Type>
        {
            typeof(string), typeof(bool),
            typeof(int), typeof(long), typeof(short), typeof(byte),
            typeof(double), typeof(float), typeof(decimal)
        };

        private static readonly Dictionary<string, string> Hints = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["GetBoardInfo"] = "Current PCB board: file name, component count, dimensions in mm/mils.",
            ["ListComponents"] = "All PCB components: designator, comment, X/Y (mm), layer, rotation, description.",
            ["ListNets"] = "All net names on the current PCB.",
            ["ListLayers"] = "All layer names of the current PCB layer stack.",
            ["ShowPcbComponent"] = "Find a component by designator and select + zoom to it on the PCB board.",
            ["SelectComponents"] = "Select PCB components whose designator or comment matches a filter.",
            ["ClearSelection"] = "Clear all selection on the PCB.",
            ["ZoomToBoard"] = "Zoom to fit the whole PCB board.",
            ["GetProjectSummary"] = "Project status: name, document counts, schematic/PCB component totals.",
            ["GetProjectDocuments"] = "List project documents: name, full path, kind, is open.",
            ["GetSchematicSheetCount"] = "Count schematic sheets in the current project.",
            ["RunCommand"] = "Execute any Altium Designer command by its ID (e.g. 'PCB:Zoom', 'Action=Board').",
            ["ShowMessage"] = "Show a message dialog in Altium Designer.",
            ["GetCurrentProjectName"] = "Full path of the focused project file.",
            ["GetCurrentDocumentName"] = "Full path of the focused document.",
            ["StartPcbServer"] = "Start the PCB server (needed before PCB access).",
            ["StartSchServer"] = "Start the schematic server (needed before SCH access).",
            ["GetProjectPcbDocumentPath"] = "Full path of the first PCB document in the current project, or null if the project has no PCB.",
            ["OpenDocument"] = "Open any project document by full path and bring it to front (kind auto-detected from extension).",
            ["OpenPcbDocument"] = "Find the first PCB document of the current project and open it (call before PCB operations if no board is open).",
            ["CreateProject"] = "Create a new PCB project (.PrjPcb) on disk and open it in Altium. Returns the project full path. directory may be empty to use the Documents folder.",
            ["CreateSchematicSheet"] = "Create a new schematic sheet (.SchDoc) at fullPath, save it and add it to the current project. Call after create_project.",
            ["CreatePcbDocument"] = "Create a new PCB document (.PcbDoc) at fullPath, save it and add it to the current project.",
            ["CreatePcbLibrary"] = "Create a new PCB library (.PcbLib) at fullPath and open it.",
            ["SaveDocument"] = "Save the currently focused document. Optional fullPath saves it (as) to that exact path, e.g. inside the project folder ('C:\\...\\Project\\Sheet1.SchDoc')."
        };

        private static readonly Dictionary<string, string> Categories = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Pcb"] = "PCB",
            ["Schematic"] = "Schematic",
            ["Project"] = "Project",
            ["Document"] = "Document",
            ["Ui"] = "UI"
        };

        public static void RegisterAltiumHelperTools()
        {
            foreach (MethodInfo m in typeof(AltiumHelper).GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (m.IsSpecialName) continue;
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length > 3) continue;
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
                    Handler = (args) => InvokeHelper(m, ps, args)
                });
            }
        }

        private static string ResolveCategory(string methodName)
        {
            foreach (var kvp in Categories)
                if (methodName.IndexOf(kvp.Key, StringComparison.OrdinalIgnoreCase) >= 0)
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
                else
                {
                    return "Error: missing required argument '" + p.Name + "' for " + m.Name;
                }
            }

            var payload = new Dictionary<string, object>
            {
                ["call"] = new Dictionary<string, object>
                {
                    ["target"] = "AI.Assistant.AltiumHelper",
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
                : "Arguments: " + string.Join(", ", ps.Select(p => p.Name + " (" + p.ParameterType.Name + ")"));
            return $"{baseText} Calls AltiumHelper.{m.Name}(). {args}";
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
                    ["description"] = p.Name + " (" + p.ParameterType.Name + ")"
                };
                if (!p.HasDefaultValue)
                    required.Add(p.Name);
            }
            return new JObject
            {
                ["type"] = "object",
                ["properties"] = props,
                ["required"] = required
            };
        }

        private static bool IsSimple(Type t)
        {
            return SimpleTypes.Contains(t) || t.IsEnum;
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
