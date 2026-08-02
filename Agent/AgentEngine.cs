using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AI.Assistant.Controls;
using Newtonsoft.Json.Linq;

namespace AI.Assistant
{
    public static class AgentEngine
    {
        private const int MaxIterations = 40;
        private const int MaxToolResultChars = 4000;

        private static string BuildSystemPrompt()
        {
            var names = new List<string>();
            foreach (var t in GetAgentTools())
                names.Add(t.Name);
            string toolList = string.Join(", ", names);

            string prompt = AgentSystemPrompt.Load();
            if (prompt == null)
            {
                prompt = DefaultPrompt();
            }
            else if (prompt.Contains(AgentSystemPrompt.ToolListToken))
            {
                prompt = prompt.Replace(AgentSystemPrompt.ToolListToken, toolList);
            }
            else
            {
                prompt += "\n\nAvailable tools: " + toolList + ".";
            }

            string context = AgentContext.Load();
            if (context != null)
                prompt += "\n\n== Altium Designer domain context ==\n" + context;
            return prompt;
        }

        private static string DefaultPrompt()
        {
            return "You are an embedded AI assistant running inside Altium Designer. " +
                "You control the currently open PCB and schematic documents through the tools listed below.\n" +
                "Available tools: {{TOOLS}}.\n" +
                "Rules:\n" +
                "- To read any data (components, nets, layers, board info, project documents) or to perform any action (show/find/select/zoom/modify), you MUST call one of the listed tools via the function-calling API. Never reply with text commands, never invent tool names, never describe steps like \"click button\" or \"run command\".\n" +
                "- When calling a tool, output a single JSON object exactly like this: {\"name\": \"tool_name\", \"arguments\": {...}}. No markdown, no code fences, no XML tags, no extra text around it.\n" +
                "- Only call tools that are in the list above.\n" +
                "- PLANNING: before starting any multi-step task (especially creating projects, schematic sheets, PCB documents, placing components or modifying the design), first output a short plan. Start the line with exactly @@PLAN@@ and list the steps, e.g.: @@PLAN@@1) create_project 'MyBoard' 2) create_schematic_sheet 'MyBoard\\Sheet1.SchDoc' 3) create_pcb_document 'MyBoard\\MyBoard.PcbDoc'. Then execute the steps with tools one by one.\n" +
                "- CLARIFICATION: if the user's request is ambiguous (missing project name, paths, library references, values), ask one short clarifying question with the @@PLAN@@ prefix instead of guessing. Do not invent project names, file paths or component references.\n" +
                "- STOPPING: if the request cannot be fulfilled with the available tools (no open project, no open document, no matching library), say so plainly in one short sentence and stop. Do NOT keep calling tools or exploring the SDK.\n" +
                "- SAVING: to save the current document use save_document. To save it into the project folder pass fullPath (use get_project_documents / get_current_document_name to learn the project folder first). If no document is open, say so and stop.\n" +
                "- The low-level sdk_invoke tool is NOT available to you. Use only the listed dedicated tools.\n" +
                "- Use the create_* and place_* tools (create_project, create_schematic_sheet, create_pcb_document, create_sch_library, create_pcb_library, save_document, place_schematic_component) to actually create objects. Never rely on run_command with dialogs for creation, and never claim success unless a tool returned 'Created'/'Placed'.\n" +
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
        }

        private static List<MCPTool> GetAgentTools()
        {
            var result = new List<MCPTool>();
            foreach (var t in MCPToolRegistry.GetAllTools())
                if (!t.Name.Equals("sdk_invoke", StringComparison.OrdinalIgnoreCase))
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
                var seenCalls = new HashSet<string>(StringComparer.Ordinal);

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
                        {
                            string planText, answerText;
                            SplitPlan(msg.Content, out planText, out answerText);
                            if (!string.IsNullOrEmpty(planText))
                                await output(AgentOutput.Plan + planText);
                            if (!string.IsNullOrEmpty(answerText))
                                await output(AgentOutput.Answer + answerText);
                        }
                        return;
                    }

                    foreach (var call in msg.ToolCalls)
                    {
                        string signature = call.FunctionName + "|" + (call.FunctionArguments ?? "");
                        if (!seenCalls.Add(signature))
                        {
                            await output(AgentOutput.Answer + "(" + call.FunctionName + " was already called with the same arguments; stopping to avoid a loop. " +
                                "If the previous result was insufficient, restate the request more specifically.)");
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

                        toolResult = LLMClient.Truncate(toolResult, MaxToolResultChars);
                        if (toolResult.Length > 0)
                        {
                            string oneLine = toolResult.Replace("\r\n", " ").Replace("\n", " ");
                            await output(AgentOutput.Result + LLMClient.Truncate(oneLine, 600));
                        }

                        messages.Add(new ChatMessage { Role = "tool", ToolCallId = call.Id, Content = toolResult });
                    }
                }

                await output(AgentOutput.Error + "Agent stopped: too many tool iterations. The task was not completed; ask a more specific question or restate it.");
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

        /// <summary>
        /// Extracts a @@PLAN@@ line (the model's step-by-step plan) from the answer text.
        /// The plan may appear anywhere in the content; the rest of the content is the answer.
        /// </summary>
        private static void SplitPlan(string content, out string planText, out string answerText)
        {
            planText = null;
            answerText = content;
            if (string.IsNullOrEmpty(content)) return;

            var planLines = new List<string>();
            var rest = new List<string>();
            foreach (string raw in content.Replace("\r\n", "\n").Split('\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith(AgentOutput.Plan, StringComparison.Ordinal))
                    planLines.Add(line.Substring(AgentOutput.Plan.Length).Trim());
                else
                    rest.Add(raw);
            }

            if (planLines.Count > 0)
            {
                planText = string.Join("\n", planLines);
                answerText = string.Join("\n", rest).Trim('\n');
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
