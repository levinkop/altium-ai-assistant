using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using AI.Assistant.Controls;
using Newtonsoft.Json.Linq;

namespace AI.Assistant
{
    public static class AgentEngine
    {
        private const int MaxIterations = 30;
        private const int MaxToolResultChars = 4000;

        private static string BuildSystemPrompt()
        {
            var names = new List<string>();
            foreach (var t in GetAgentTools())
                names.Add(t.Name);
            string toolList = string.Join(", ", names);

            string prompt = "You are an embedded AI assistant running inside Altium Designer. " +
                "You control the currently open PCB and schematic documents through the tools listed below.\n" +
                "Available tools: " + toolList + ".\n" +
                "Rules:\n" +
                "- To read any data (components, nets, layers, board info, project documents) or to perform any action (show/find/select/zoom/modify), you MUST call one of the listed tools via the function-calling API. Never reply with text commands, never invent tool names, never describe steps like \"click button\" or \"run command\".\n" +
                "- When calling a tool, output a single JSON object exactly like this: {\"name\": \"tool_name\", \"arguments\": {...}}. No markdown, no code fences, no XML tags, no extra text around it.\n" +
                "- Only call tools that are in the list above.\n" +
                "- To show/find/highlight a component on the schematic, use show_schematic_component with its designator.\n" +
                "- To show/find/highlight a component on the PCB board, use show_pcb_component with its designator (it selects the component and zooms to it on the board).\n" +
                "- If the user asks for a PCB operation but no PCB document is open, first call open_pcb_document (or get_project_documents + open_document with the PCB file path) to open the project's PCB board, then retry the operation.\n" +
                "- show_pcb_component and select_components open the project's PCB document automatically when none is open.\n" +
                "- Never call the same tool twice with the same arguments. Once a tool call succeeded and produced the requested data or action, stop and answer the user directly.\n" +
                "- Gather facts with tools first. Never invent component designators, nets, positions, counts or any data - verify with the tools.\n" +
                "- If a tool result does not contain the requested data, say plainly that it is unavailable; do not guess.\n" +
                "- After a modification, verify with a read tool when possible.\n" +
                "- Summarize JSON tool output concisely; keep units and numbers.\n" +
                "- Reply in the same language as the user's latest message (Russian if the user writes in Russian, English if English).\n" +
                "- Keep answers brief: a few short sentences or a compact bullet list. Include only what the user asked for; no fluff.\n" +
                "- Only claim an action was completed if a tool actually succeeded.\n" +
                "- Do not echo tool arguments back at length; a short note is enough.";

            string context = LoadContextFile();
            if (context != null)
                prompt += "\n\n== Altium Designer domain context ==\n" + context;
            return prompt;
        }

        private static string LoadContextFile()
        {
            var candidates = new List<string>
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "AI Assistant", "altium_context.md")
            };
            try
            {
                string asmDir = Path.GetDirectoryName(typeof(AgentEngine).Assembly.Location);
                if (!string.IsNullOrEmpty(asmDir))
                    candidates.Add(Path.Combine(asmDir, "altium_context.md"));
            }
            catch { }
            candidates.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "altium_context.md"));

            foreach (string path in candidates)
            {
                try
                {
                    if (File.Exists(path))
                        return File.ReadAllText(path);
                }
                catch { }
            }
            return null;
        }

        private static List<MCPTool> GetAgentTools()
        {
            var result = new List<MCPTool>();
            foreach (var t in MCPToolRegistry.GetAllTools())
                result.Add(t);
            return result;
        }

        public static async Task RunAsync(List<ChatMessage> messages, string prompt, Func<string, Task> output, CancellationToken ct)
        {
            var profile = AgentManager.Instance.Active;
            if (profile == null)
            {
                await output(AgentOutput.Error + "No agent provider configured. Edit agents.json and restart Altium.");
                return;
            }

            bool isLocal = profile.Base != null &&
                (profile.Base.IndexOf("localhost", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 profile.Base.IndexOf("127.0.0.1", StringComparison.OrdinalIgnoreCase) >= 0);
            if (string.IsNullOrWhiteSpace(profile.Key) && !isLocal)
                await output(AgentOutput.Info + "Hint: agent key is empty for '" + profile.Name + "'. Set it in agents.json if the provider requires one.");

            if (messages == null)
                messages = new List<ChatMessage>();
            if (messages.Count == 0 || messages[0].Role != "system")
                messages.Insert(0, new ChatMessage { Role = "system", Content = BuildSystemPrompt() });
            string userPrompt = ContainsCyrillic(prompt)
                ? prompt + "\n(\u041e\u0442\u0432\u0435\u0442\u044c \u043a\u0440\u0430\u0442\u043a\u043e \u0438 \u0442\u043e\u043b\u044c\u043a\u043e \u043d\u0430 \u0440\u0443\u0441\u0441\u043a\u043e\u043c \u044f\u0437\u044b\u043a\u0435.)"
                : prompt + "\n(Reply briefly.)";
            messages.Add(new ChatMessage { Role = "user", Content = userPrompt });

            var client = new LLMClient();

            try
            {
                string lastSignature = null;
                string lastResult = null;

                for (int i = 0; i < MaxIterations; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var result = await client.ChatAsync(messages, GetAgentTools(), ct);
                    if (result.Error != null)
                    {
                        await output(AgentOutput.Error + "LLM error: " + result.Error);
                        return;
                    }

                    var msg = result.Message;
                    messages.Add(msg);

                    if (msg.ToolCalls == null || msg.ToolCalls.Count == 0)
                    {
                        if (!string.IsNullOrEmpty(msg.Content))
                            await output(AgentOutput.Answer + msg.Content);
                        return;
                    }

                    foreach (var call in msg.ToolCalls)
                    {
                        string signature = call.FunctionName + "|" + (call.FunctionArguments ?? "");
                        if (lastSignature != null && signature == lastSignature)
                        {
                            string prev = LLMClient.Truncate(lastResult ?? "", 400).Replace("\r\n", " ").Replace("\n", " ");
                            await output(AgentOutput.Answer + "(" + call.FunctionName + " was already called with the same arguments and succeeded: " + prev + ")");
                            return;
                        }

                        string args = LLMClient.Truncate(call.FunctionArguments ?? "", 200);
                        await output(AgentOutput.Step + call.FunctionName + "(" + args + ")");

                        string toolResult;
                        try
                        {
                            var tool = MCPToolRegistry.GetTool(call.FunctionName);
                            if (tool == null)
                                toolResult = "Error: unknown tool '" + call.FunctionName + "'";
                            else
                                toolResult = tool.Handler(ParseArguments(call.FunctionArguments)) ?? "";
                        }
                        catch (Exception ex)
                        {
                            toolResult = "Error: " + ex.Message;
                        }

                        lastSignature = signature;
                        lastResult = toolResult;

                        toolResult = LLMClient.Truncate(toolResult, MaxToolResultChars);
                        if (toolResult.Length > 0)
                        {
                            string oneLine = toolResult.Replace("\r\n", " ").Replace("\n", " ");
                            await output(AgentOutput.Result + LLMClient.Truncate(oneLine, 600));
                        }

                        messages.Add(new ChatMessage { Role = "tool", ToolCallId = call.Id, Content = toolResult });
                    }
                }

                await output(AgentOutput.Error + "Agent stopped: too many tool iterations.");
            }
            catch (OperationCanceledException)
            {
                await output(AgentOutput.Error + "Stopped by user.");
            }
            catch (Exception ex)
            {
                await output(AgentOutput.Error + "Agent error: " + ex.Message);
            }
        }

        private static Dictionary<string, object> ParseArguments(string arguments)
        {
            var dict = new Dictionary<string, object>();
            if (string.IsNullOrWhiteSpace(arguments)) return dict;

            try
            {
                var obj = JObject.Parse(arguments);
                foreach (var prop in obj.Properties())
                    dict[prop.Name] = ConvertToken(prop.Value);
            }
            catch
            {
            }
            return dict;
        }

        private static bool ContainsCyrillic(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (char c in text)
                if (c >= '\u0400' && c <= '\u04FF')
                    return true;
            return false;
        }

        private static object ConvertToken(JToken token)
        {
            switch (token.Type)
            {
                case JTokenType.Object:
                    var dict = new Dictionary<string, object>();
                    foreach (var prop in ((JObject)token).Properties())
                        dict[prop.Name] = ConvertToken(prop.Value);
                    return dict;
                case JTokenType.Array:
                    var list = new List<object>();
                    foreach (var item in (JArray)token)
                        list.Add(ConvertToken(item));
                    return list;
                case JTokenType.Integer: return token.Value<long>();
                case JTokenType.Float: return token.Value<double>();
                case JTokenType.Boolean: return token.Value<bool>();
                case JTokenType.Null: return null;
                default: return token.ToString();
            }
        }
    }
}
