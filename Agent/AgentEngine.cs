using System;
using System.Collections.Generic;
using System.Text;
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

            string skills = AgentSkills.PromptSummary();
            if (skills != null)
                prompt += "\n\n== Agent skills (call skill_read(id) to load a workflow) ==\n" + skills;

            prompt += "\n\n== Memory ==\nProject memory (memory_read/memory_append, scope=project) persists design decisions " +
                "and user preferences across sessions. Read it before non-trivial design work; append important decisions.";
            return prompt;
        }

        /// <summary>
        /// Keeps the conversation within a sane size: tool results older than the last
        /// few messages are compacted to a short stub (the full data was already used).
        /// Results that still look like pin-table data (datasheet_datasheet_pin_parse /
        /// datasheet_pin_table) are preserved for longer - the model needs them until it
        /// has built the symbol.
        /// </summary>
        private static void CompactMessages(List<ChatMessage> messages)
        {
            const int keepRecent = 12;
            const int keepPinResults = 24;
            const int stubLen = 800;
            int toolCount = 0;
            int pinCount = 0;
            for (int i = messages.Count - 1; i >= 0; i--)
            {
                if (messages[i].Role != "tool") continue;
                toolCount++;
                string c = messages[i].Content;
                bool isPinData = !string.IsNullOrEmpty(c) &&
                    (c.IndexOf("\"designator\"", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     c.IndexOf("pin", StringComparison.OrdinalIgnoreCase) >= 0 && c.Length > 2000);
                if (isPinData)
                {
                    pinCount++;
                    if (pinCount <= keepPinResults) continue;
                }
                else if (toolCount <= keepRecent)
                {
                    continue;
                }
                if (!string.IsNullOrEmpty(c) && c.Length > stubLen)
                    messages[i].Content = c.Substring(0, stubLen) + "... (compacted)";
            }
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
                "- PATHS AND NAMES: never invent file paths, project names, document names, designators or values. Before creating, opening or saving any file, call get_current_project_name and get_project_documents to learn the real project folder and document list, then use those exact paths. open_document fails for any path that did not come from a tool result; a path in your own reply text does not prove it exists.\n" +
                "- ARGUMENTS: pass exactly the argument names described for each tool and use the example call in its description as a template. Do not rename arguments, do not guess argument names, and never pass values the tool schema does not define.\n" +
                "- STOPPING: if the request cannot be fulfilled with the available tools (no open project, no open document, no matching library), say so plainly in one short sentence and stop. Do NOT keep calling tools or exploring the SDK.\n" +
                "- SAVING: to save the current document use save_document. To save it into the project folder pass fullPath (use get_project_documents / get_current_document_name to learn the project folder first). If no document is open, say so and stop.\n" +
                "- The low-level sdk_invoke tool is NOT available to you. Use only the listed dedicated tools.\n" +
                "- Use the create_* tools (create_project, create_schematic_sheet, create_pcb_document, create_pcb_library, save_document) to actually create objects. Never rely on run_command with dialogs for creation, and never claim success unless a tool returned 'Created'/'Placed'.\n" +
                "- To show/find/highlight a component on the PCB board, use show_pcb_component with its designator (it selects the component and zooms to it on the board).\n" +
                "- If the user asks for a PCB operation but no PCB document is open, first call open_pcb_document (or get_project_documents + open_document with the PCB file path) to open the project's PCB board, then retry the operation.\n" +
                "- show_pcb_component and select_components open the project's PCB document automatically when none is open.\n" +
                "- Never call the same tool twice with the same arguments. Once a tool call succeeded and produced the requested data or action, stop and answer the user directly.\n" +
                "- Gather facts with tools first. Never invent component designators, nets, positions, counts or any data - verify with the tools.\n" +
                "- If a tool result does not contain the requested data, say plainly that it is unavailable; do not guess.\n" +
                "- After a modification, verify with a read tool when possible.\n" +
                "- Summarize JSON tool output concisely; keep units and numbers.\n" +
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

        private static int _toolCatalogBytes = -1;

        /// <summary>Approximate serialized size of the tools[] array sent on every request
        /// (constant per session, cached).</summary>
        private static long ToolCatalogBytes()
        {
            if (_toolCatalogBytes < 0)
            {
                long n = 0;
                foreach (var t in GetAgentTools())
                {
                    n += (t.Name?.Length ?? 0) + (t.Description?.Length ?? 0);
                    if (t.InputSchema != null)
                        try { n += t.InputSchema.ToString(Newtonsoft.Json.Formatting.None).Length; } catch { }
                    n += 64;
                }
                _toolCatalogBytes = (int)n;
            }
            return _toolCatalogBytes;
        }

        private static long MessagesBytes(List<ChatMessage> messages)
        {
            long b = 0;
            foreach (var m in messages)
            {
                b += (m.Content?.Length ?? 0) + 32;
                if (m.ToolCalls != null)
                    foreach (var tc in m.ToolCalls)
                        b += (tc.FunctionName?.Length ?? 0) + (tc.FunctionArguments?.Length ?? 0) + 64;
            }
            return b;
        }

        private static string SummaryLine(int iterations, long toolCalls, long sentBytes)
        {
            long tokens = (sentBytes + 3) / 4;
            return "Run: " + (iterations + 1) + " step(s), " + toolCalls + " tool call(s), ~" +
                tokens + " tokens (~" + (sentBytes / 1024) + " KB) sent to the model.";
        }

        public static async Task RunAsync(List<ChatMessage> messages, string prompt, Func<string, Task> output, CancellationToken ct)
        {
            var profile = App.Agents?.Active;
            if (profile == null)
            {
                await output(AgentOutput.Error + "No model connected. Use the model button in the panel and choose 'Connect API keys...' (or Settings) to add one, then send the request again.");
                return;
            }

            bool isLocal = AgentProfile.IsLocalUrl(profile.Base);
            if (string.IsNullOrWhiteSpace(profile.Key) && !isLocal)
                await output(AgentOutput.Info + "Hint: agent key is empty for '" + profile.Name + "'. Set it in agents.json if the provider requires one.");

            if (messages == null)
                messages = new List<ChatMessage>();
            if (messages.Count == 0 || messages[0].Role != "system")
            {
                string sys = BuildSystemPrompt();
                ServerLog.Write("LLM", "system_prompt bytes=" + sys.Length + " ~tokens=" + ((sys.Length + 3) / 4));
                messages.Insert(0, new ChatMessage { Role = "system", Content = sys });
            }
            string userPrompt = ContainsCyrillic(prompt)
                ? prompt + "\n(\u041e\u0442\u0432\u0435\u0442\u044c \u043a\u0440\u0430\u0442\u043a\u043e \u0438 \u0442\u043e\u043b\u044c\u043a\u043e \u043d\u0430 \u0440\u0443\u0441\u0441\u043a\u043e\u043c \u044f\u0437\u044b\u043a\u0435.)"
                : prompt + "\n(Reply briefly.)";
            messages.Add(new ChatMessage { Role = "user", Content = userPrompt });

            var client = new LLMClient();

            try
            {
                long totalSentBytes = 0;
                long toolCalls = 0;
                string lastSignature = null;

                for (int i = 0; i < MaxIterations; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    CompactMessages(messages);

                    // Stream the model's answer text live (first token arrives fast, stop works mid-token).
                    var stream = new StreamAssembler(output);
                    var result = await client.ChatStreamAsync(messages, GetAgentTools(), ct, stream.AppendAsync);
                    if (result.Error != null)
                    {
                        await output(AgentOutput.Error + "LLM error: " + result.Error);
                        return;
                    }

                    var msg = result.Message;
                    messages.Add(msg);

                    if (msg.ToolCalls == null || msg.ToolCalls.Count == 0)
                    {
                        await stream.FinishAsync();
                        // Fallback for non-streaming providers (Anthropic) or an empty stream:
                        // emit plan/answer in one shot as before.
                        if (!stream.StreamedAny && !string.IsNullOrEmpty(msg.Content))
                        {
                            string planText, answerText;
                            SplitPlan(msg.Content, out planText, out answerText);
                            if (!string.IsNullOrEmpty(planText))
                                await output(AgentOutput.Plan + planText);
                            if (!string.IsNullOrEmpty(answerText))
                                await output(AgentOutput.Answer + answerText);
                            await output(AgentOutput.Info + SummaryLine(i, toolCalls, totalSentBytes));
                        }
                        return;
                    }

                    foreach (var call in msg.ToolCalls)
                    {
                        string signature = call.FunctionName + "|" + (call.FunctionArguments ?? "");
                        // Loop guard: block only a call that repeats IMMEDIATELY after the same
                        // call. A repeated state query after other tools ran in between (e.g.
                        // create_sch_library fails -> get_open_library_info again) is legitimate
                        // and must be allowed, otherwise the agent dead-ends.
                        if (signature == lastSignature)
                        {
                            await output(AgentOutput.Answer + "(" + call.FunctionName + " was already called with the same arguments; stopping to avoid a loop. " +
                                "If the previous result was insufficient, restate the request more specifically.)");
                            CloseOutToolCalls(messages, msg);
                            return;
                        }
                        lastSignature = signature;

                        string args = LLMClient.Truncate(call.FunctionArguments ?? "", 200);
                        await output(AgentOutput.Step + call.FunctionName + "(" + args + ")");

                        ToolResult toolResult;
                        MCPTool tool = null;
                        try
                        {
                            tool = MCPToolRegistry.GetTool(call.FunctionName);
                            if (tool == null)
                                toolResult = ToolResult.Failure("unknown tool '" + call.FunctionName + "'");
                            else
                                toolResult = tool.Handler(ParseArguments(call.FunctionArguments));
                        }
                        catch (Exception ex)
                        {
                            toolResult = ToolResult.Failure("Error: " + ex.Message);
                        }

                        string resultText = toolResult.ToString();
                        int cap = MaxToolResultChars;
                        if (tool != null && tool.MaxResultChars.HasValue)
                            cap = Math.Max(cap, tool.MaxResultChars.Value);
                        resultText = LLMClient.Truncate(resultText, cap);
                        if (resultText.Length > 0)
                        {
                            string oneLine = resultText.Replace("\r\n", " ").Replace("\n", " ");
                            await output(AgentOutput.Result + (toolResult.IsError ? "err:" : "ok:") + LLMClient.Truncate(oneLine, 600));
                        }

                        messages.Add(new ChatMessage { Role = "tool", ToolCallId = call.Id, Content = resultText });
                    }
                    toolCalls += msg.ToolCalls.Count;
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
        /// Adds a well-formed 'tool' message for every tool call of the given assistant
        /// message that has no response yet. The API requires each assistant 'tool_calls'
        /// message to be followed by a 'tool' message per 'tool_call_id'; otherwise the
        /// next request in the same session fails with HTTP 400.
        /// </summary>
        private static void CloseOutToolCalls(List<ChatMessage> messages, ChatMessage msg)
        {
            if (msg.ToolCalls == null) return;
            foreach (var call in msg.ToolCalls)
            {
                if (messages.Exists(m => m.Role == "tool" && m.ToolCallId == call.Id)) continue;
                messages.Add(new ChatMessage
                {
                    Role = "tool",
                    ToolCallId = call.Id,
                    Content = "Error: agent stopped before executing this call (repeated call with the same arguments)."
                });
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
            if (string.IsNullOrWhiteSpace(arguments)) return new Dictionary<string, object>();
            try
            {
                return JsonUtil.ToDictionary(JObject.Parse(arguments));
            }
            catch
            {
                return new Dictionary<string, object>();
            }
        }

        private static bool ContainsCyrillic(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (char c in text)
                if (c >= '\u0400' && c <= '\u04FF')
                    return true;
            return false;
        }

        /// <summary>
        /// Turns a stream of LLM text deltas into plan/answer output lines. Delimits on
        /// newlines so @@PLAN@@-prefixed lines are routed to the plan card and the rest
        /// to the answer bubble; the answer is flushed in chunks for smooth pacing. The
        /// full accumulated text is returned by the client for the conversation history.
        /// </summary>
        private sealed class StreamAssembler
        {
            private readonly Func<string, Task> _output;
            private readonly StringBuilder _lineBuf = new StringBuilder();
            private readonly StringBuilder _answerBuf = new StringBuilder();
            private readonly StringBuilder _planBuf = new StringBuilder();
            private const int FlushThreshold = 120;

            public bool StreamedAny { get; private set; }

            public StreamAssembler(Func<string, Task> output)
            {
                _output = output;
            }

            public async Task AppendAsync(string delta)
            {
                if (string.IsNullOrEmpty(delta)) return;
                _lineBuf.Append(delta);
                string s = _lineBuf.ToString();
                int lastNl = s.LastIndexOf('\n');
                if (lastNl < 0) return;
                string complete = s.Substring(0, lastNl);
                _lineBuf.Clear();
                _lineBuf.Append(s.Substring(lastNl + 1));
                foreach (string rawLine in complete.Replace("\r\n", "\n").Split('\n'))
                    Route(rawLine);
                await FlushAnswerAsync();
            }

            private void Route(string rawLine)
            {
                string line = rawLine.Trim();
                if (line.Length == 0)
                {
                    if (_answerBuf.Length > 0) _answerBuf.Append('\n');
                    return;
                }
                if (line.StartsWith(AgentOutput.Plan, StringComparison.Ordinal))
                    _planBuf.AppendLine(line.Substring(AgentOutput.Plan.Length).Trim());
                else
                    _answerBuf.AppendLine(rawLine);
                StreamedAny = true;
            }

            private async Task FlushAnswerAsync()
            {
                if (_answerBuf.Length < FlushThreshold) return;
                string chunk = _answerBuf.ToString();
                _answerBuf.Clear();
                await _output(AgentOutput.Answer + chunk);
            }

            /// <summary>Flushes the trailing partial line, the remaining answer and the plan card.</summary>
            public async Task FinishAsync()
            {
                if (_lineBuf.Length > 0)
                {
                    Route(_lineBuf.ToString());
                    _lineBuf.Clear();
                }
                if (_answerBuf.Length > 0)
                {
                    string chunk = _answerBuf.ToString();
                    _answerBuf.Clear();
                    await _output(AgentOutput.Answer + chunk);
                }
                if (_planBuf.Length > 0)
                    await _output(AgentOutput.Plan + _planBuf.ToString().Trim('\n'));
            }
        }
    }
}
