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
            ["ListSchematicComponents"] = "All schematic components across all project sheets: designator, lib reference, document.",
            ["ShowSchematicComponent"] = "Find a component by designator and open/highlight/zoom to it in the schematic.",
            ["ShowPcbComponent"] = "Find a component by designator and select + zoom to it on the PCB board.",
            ["SelectComponents"] = "Select PCB components whose designator or comment matches a filter.",
            ["ClearSelection"] = "Clear all selection on the PCB.",
            ["ZoomToBoard"] = "Zoom to fit the whole PCB board.",
            ["GetProjectSummary"] = "Project status: name, document counts, schematic/PCB component totals.",
            ["GetProjectDocuments"] = "List project documents: name, full path, kind, is open.",
            ["GetSchematicSheetCount"] = "Count schematic sheets in the current project.",
            ["GetSchComponentCount"] = "Total schematic component count in the current project.",
            ["RunCommand"] = "Execute any Altium Designer command by its ID (e.g. 'PCB:Zoom', 'Action=Board').",
            ["ShowMessage"] = "Show a message dialog in Altium Designer.",
            ["GetCurrentProjectName"] = "Full path of the focused project file.",
            ["GetCurrentDocumentName"] = "Full path of the focused document.",
            ["StartPcbServer"] = "Start the PCB server (needed before PCB access).",
            ["StartSchServer"] = "Start the schematic server (needed before SCH access).",
            ["GetProjectPcbDocumentPath"] = "Full path of the first PCB document in the current project, or null if the project has no PCB.",
            ["OpenDocument"] = "Open any project document by full path and bring it to front (kind auto-detected from extension).",
            ["OpenPcbDocument"] = "Find the first PCB document of the current project and open it (call before PCB operations if no board is open)."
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

                MCPToolRegistry.RegisterTool(new MCPTool
                {
                    Name = ToSnake(m.Name),
                    Description = BuildDescription(m, ps),
                    InputSchema = BuildSchema(ps),
                    Handler = (args) => InvokeHelper(m, ps, args)
                });
            }
        }

        private static string InvokeHelper(MethodInfo m, ParameterInfo[] ps, Dictionary<string, object> args)
        {
            var callArgs = new List<object>();
            foreach (ParameterInfo p in ps)
            {
                if (args != null && args.ContainsKey(p.Name) && args[p.Name] != null)
                    callArgs.Add(args[p.Name]);
                else if (p.HasDefaultValue)
                    callArgs.Add(p.DefaultValue);
                else
                    callArgs.Add(null);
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
