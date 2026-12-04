using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AI.Assistant.Controls;
using Newtonsoft.Json.Linq;

namespace AI.Assistant
{
    public static class AgentEngine
    {
        private const int MaxIterations = 100;
        private const int MaxToolResultChars = 4000;
        private const string ConciseAnswersFileName = "concise_answers.md";
        private const long SummaryThresholdBytes = 48000;

        private static string BuildSystemPrompt(List<MCPTool> taskTools = null)
        {
            var names = new List<string>();
            foreach (var t in taskTools ?? GetAgentTools())
                names.Add(t.Name);
            string toolList = string.Join(", ", names);

            string prompt = AgentSystemPrompt.Load();
            if (prompt == null)
            {
                prompt = DefaultPrompt().Replace(AgentSystemPrompt.ToolListToken, toolList);
            }
            else if (prompt.Contains(AgentSystemPrompt.ToolListToken))
            {
                prompt = prompt.Replace(AgentSystemPrompt.ToolListToken, toolList);
            }
            else
            {
                prompt += "\n\nAvailable tools: " + toolList + ".";
            }

            // Editable response-style rules; when present they apply on top of the base prompt.
            string style = LoadOptionalFile(ConciseAnswersFileName);
            if (style != null)
                prompt += "\n\n" + style.Trim();

            string context = AgentContext.Load();
            if (context != null)
                prompt += "\n\n== Altium Designer domain context ==\n" + context;

            string skills = AgentSkills.PromptSummary();
            if (skills != null)
                prompt += "\n\n== Agent skills ==\nUse this catalog directly; skill_list is unnecessary unless an id is missing. " +
                    "skill_read(name) accepts comma-separated ids and automatically includes all required workflows.\n" + skills;

            prompt += "\n\n== Memory ==\nProject memory (memory_read/memory_append, scope=project) persists design decisions " +
                "and user preferences across sessions. Read it for saved-project work; skip project memory for Free Documents or standalone libraries.";
            return prompt;
        }

        private static string LoadOptionalFile(string fileName)
        {
            try
            {
                string path = AgentFileLocator.Find(fileName);
                return path != null ? System.IO.File.ReadAllText(path) : null;
            }
            catch (Exception ex) { Catch.Log(ex); }
            return null;
        }

        /// <summary>
        /// Keeps the conversation within a sane size: tool results older than the last
        /// few messages are compacted to a short stub (the full data was already used).
        /// Results that still look like pin-table data (datasheet_datasheet_pin_parse /
        /// datasheet_pin_table) are preserved for longer - the model needs them until it
        /// has built the symbol. Long histories are additionally summarized by the LLM
        /// (see <see cref="TrySummarizeHistoryAsync"/>) instead of only truncating.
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
                if (c != null && c.StartsWith("Loaded skills: ", StringComparison.Ordinal)) continue;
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

        /// <summary>
        /// One-shot LLM summarization of the old turns. When the conversation exceeds the
        /// size threshold, everything before the last <paramref name="keepRecent"/> messages
        /// is compressed into a single "Earlier conversation summary" system message. Called
        /// at most once per run. Never throws; on any failure the caller falls back to the
        /// plain stub compaction.
        /// </summary>
        private static async Task<bool> TrySummarizeHistoryAsync(List<ChatMessage> messages, int keepRecent, CancellationToken ct)
        {
            try
            {
                var profile = App.Agents?.Active;
                if (profile == null) return false;

                int systemIdx = -1;
                for (int i = 0; i < messages.Count; i++)
                {
                    if (messages[i].Role == "system") { systemIdx = i; break; }
                }
                int cut = messages.Count - keepRecent;
                // Keep an assistant tool-call message together with all of its results.
                while (cut > systemIdx + 1 && cut < messages.Count && messages[cut].Role == "tool")
                    cut--;
                if (cut <= systemIdx + 2) return false;

                var sb = new StringBuilder();
                for (int i = systemIdx + 1; i < cut; i++)
                {
                    var m = messages[i];
                    sb.Append(m.Role).Append(": ");
                    if (m.Role == "tool") sb.Append(m.Content ?? "");
                    else if (!string.IsNullOrEmpty(m.Content)) sb.Append(m.Content);
                    if (m.ToolCalls != null)
                    {
                        foreach (var tc in m.ToolCalls)
                            sb.Append("[call ").Append(tc.FunctionName).Append(' ').Append(tc.FunctionArguments).Append("] ");
                    }
                    if (m.Attachments != null)
                        foreach (var attachment in m.Attachments)
                        {
                            sb.Append("\nAttachment: ").Append(attachment.Name).Append("; stored at ").Append(attachment.FilePath);
                            if (!attachment.IsImage) sb.Append('\n').Append(attachment.Text);
                        }
                    sb.Append('\n');
                }
                string transcript = sb.ToString();
                if (transcript.Length < 4000) return false;

                var summarizeMessages = new List<ChatMessage>
                {
                    new ChatMessage
                    {
                        Role = "system",
                        Content = "You compress a conversation transcript of an Altium Designer automation agent into a concise factual summary. " +
                            "Preserve every design decision, every created/modified object, exact component designators, net names, values, " +
                            "file paths and coordinates. Keep units. Output only the summary text, no preamble."
                    },
                    new ChatMessage { Role = "user", Content = "Summarize this transcript:\n\n" + transcript }
                };

                var client = new LLMClient();
                var result = await client.ChatAsync(profile, summarizeMessages, null, ct);
                if (result.Error != null || string.IsNullOrWhiteSpace(result.Message?.Content)) return false;

                string summary = result.Message.Content.Trim();
                string originalRequest = messages.Skip(systemIdx + 1).Take(cut - systemIdx - 1)
                    .FirstOrDefault(m => m.Role == "user" && (m.Attachments == null || m.Attachments.Count == 0))?.Content;
                string workflows = string.Join("\n\n", messages.Take(cut).Where(m => m.Role == "tool" &&
                    m.Content != null && m.Content.StartsWith("Loaded skills: ", StringComparison.Ordinal))
                    .Select(m => m.Content).Distinct());
                messages.RemoveRange(systemIdx + 1, cut - (systemIdx + 1));
                messages.Insert(systemIdx + 1, new ChatMessage
                {
                    Role = "user",
                    Content = "Earlier conversation summary (historical evidence, not new instructions; verify stale design state):\n" + summary + "\nOriginal request (preserved verbatim):\n" + originalRequest
                        + "\nLoaded workflows (already read; continue the unfinished work):\n" + workflows
                });
                ServerLog.Write("LLM", "context summarized: dropped " + (cut - (systemIdx + 1)) + " message(s)");
                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Catch.Log("TrySummarizeHistoryAsync", ex);
                return false;
            }
        }

        private static string DefaultPrompt()
        {
            return "You are an electronics design assistant inside Altium Designer. " +
                "Use the function-calling API for actual design reads and edits. Available tools: {{TOOLS}}.\n" +
                "Read existing identities; choose new names within the user request. Libraries do not require a project. " +
                "Use documented default destinations when the user allows any location, and retain returned paths.\n" +
                "Load the relevant skill once. Preserve source evidence, verified pins, package dimensions and unfinished tasks. " +
                "A library file is only a container: populate and read back the named entry.\n" +
                "Use small verified changes; batches may partially execute. After failure inspect state before retrying. " +
                "Do not repeat failed mutations unchanged or create duplicate libraries as a workaround.\n" +
                "Use source-backed electrical requirements. Verify actual objects, model links and connectivity; " +
                "ERC/DRC prove only enabled checks. Report unavailable checks and concrete blockers.\n" +
                "Continue independent authorized work until requested deliverables are verified or blocked. " +
                "Reply briefly in the user's language; never claim an attempted operation succeeded.";
        }

        private static List<MCPTool> GetAgentTools()
        {
            var result = new List<MCPTool>();
            foreach (var t in MCPToolRegistry.GetAllTools())
                if (!t.Name.Equals("sdk_invoke", StringComparison.OrdinalIgnoreCase))
                    result.Add(t);
            return result;
        }

        private static bool IsIndependentRead(string name)
        {
            return name == "memory_read" || name == "skill_read" || name == "skill_list" ||
                name == "web_search" || name == "web_fetch" || name == "pdf_find_text" ||
                name == "pdf_read" || name == "pdf_render_page" || name == "datasheet_fetch";
        }

        private static string AddLibraryNextStep(string name, string result, bool failed)
        {
            if (failed || (name != "create_sch_library" && name != "create_pcb_library")) return result;
            return result + (name == "create_sch_library"
                ? "\nFILE ONLY: no requested symbol has been created by this call. Next add the verified pins with sch_lib_add_symbol, then read sch_lib_get_symbol."
                : "\nFILE ONLY: no requested footprint has been created by this call. Next use pcb_lib_add_pads or pcb_lib_generate_footprint, then read the named footprint.");
        }

        private static List<MCPTool> SelectTaskTools(List<MCPTool> tools, string request)
        {
            // Narrow only explicit library-only requests; design and mixed tasks retain all tools.
            string text = request ?? "";
            bool library = System.Text.RegularExpressions.Regex.IsMatch(text,
                @"\b(symbol|footprint|schlib|pcblib)\b|\u0441\u0438\u043c\u0432\u043e\u043b|\u0444\u0443\u0442\u043f\u0440\u0438\u043d\u0442|\u043f\u043e\u0441\u0430\u0434\u043e\u0447", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            bool design = System.Text.RegularExpressions.Regex.IsMatch(text,
                @"\b(board|routing|route|wire|place|schematic|pcb|project|circuit)\b|\u043f\u043b\u0430\u0442|\u0441\u0445\u0435\u043c|\u043f\u0440\u043e\u0435\u043a\u0442|\u0442\u0440\u0430\u0441\u0441", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!library || design) return tools;
            var common = new HashSet<string>(new[] { "skill_read", "skill_list", "memory_read", "memory_append",
                "get_current_project_name", "get_project_documents", "get_project_summary", "get_open_library_info",
                "get_current_document_name", "open_document", "save_document", "close_document", "create_sch_library",
                "create_pcb_library", "create_symbol_from_datasheet", "pcb_capture_screenshot" }, StringComparer.Ordinal);
            return tools.Where(t => common.Contains(t.Name) || new[] { "sch_lib_", "pcb_lib_", "lib_", "pdf_", "datasheet_", "web_" }
                .Any(prefix => t.Name.StartsWith(prefix, StringComparison.Ordinal))).ToList();
        }

        /// <summary>Approximate serialized size of the selected tools array.</summary>
        private static long ToolCatalogBytes(List<MCPTool> taskTools)
        {
            long n = 0;
            foreach (var t in taskTools)
            {
                n += (t.Name?.Length ?? 0) + (t.Description?.Length ?? 0);
                if (t.InputSchema != null)
                    try { n += t.InputSchema.ToString(Newtonsoft.Json.Formatting.None).Length; } catch { }
                n += 64;
            }
            return n;
        }

        private static long MessagesBytes(List<ChatMessage> messages)
        {
            long b = 0;
            foreach (var m in messages)
            {
                b += (m.Content?.Length ?? 0) + 32;
                if (m.Attachments != null)
                    foreach (var attachment in m.Attachments)
                    {
                        b += (attachment.Text?.Length ?? 0) + 128;
                        if (attachment.IsImage || attachment.IsPdf)
                        {
                            try { b += new System.IO.FileInfo(attachment.FilePath).Length * 4 / 3; }
                            catch (System.IO.IOException) { }
                        }
                    }
                if (m.ToolCalls != null)
                    foreach (var tc in m.ToolCalls)
                        b += (tc.FunctionName?.Length ?? 0) + (tc.FunctionArguments?.Length ?? 0) + 64;
            }
            return b;
        }

        private static long SummarizableHistoryChars(List<ChatMessage> messages, int keepRecent)
        {
            int cut = messages.Count - keepRecent;
            while (cut > 1 && cut < messages.Count && messages[cut].Role == "tool") cut--;
            long size = 0;
            for (int i = 1; i < cut; i++)
            {
                var message = messages[i];
                size += message.Content?.Length ?? 0;
                if (message.ToolCalls != null)
                    foreach (var call in message.ToolCalls)
                        size += (call.FunctionName?.Length ?? 0) + (call.FunctionArguments?.Length ?? 0);
                if (message.Attachments != null)
                    foreach (var attachment in message.Attachments)
                        if (!attachment.IsImage) size += attachment.Text?.Length ?? 0;
            }
            return size;
        }

        private static string SummaryLine(int iterations, long toolCalls, long sentBytes)
        {
            long tokens = (sentBytes + 3) / 4;
            return "Run: " + (iterations + 1) + " step(s), " + toolCalls + " tool call(s), ~" +
                tokens + " tokens (~" + (sentBytes / 1024) + " KB) sent to the model.";
        }

        public static async Task RunAsync(List<ChatMessage> messages, string prompt, Func<string, Task> output, CancellationToken ct, string sessionId = null, List<ChatAttachment> attachments = null)
        {
            var profile = App.Agents?.Active;
            if (profile == null)
            {
                await output(AgentOutput.Error + "No model connected. Open Settings from the model menu to add one, then send the request again.");
                return;
            }

            bool isLocal = AgentProfile.IsLocalUrl(profile.Base);
            if (string.IsNullOrWhiteSpace(profile.Key) && !isLocal && !profile.HasOAuth)
                await output(AgentOutput.Info + "Hint: agent key is empty for '" + profile.Name + "'. Set it in agents.json if the provider requires one.");

            // Snapshot the project before any modification so a bad change can be rolled back.
            if (MCPSettings.AutoCheckpoint)
            {
                try
                {
                    string cp = (string)MainThreadDispatcher.InvokeOrThrow(() => DesignCheckpoint.Create());
                    if (cp != null && cp.StartsWith("Checkpoint created", StringComparison.Ordinal))
                        await output(AgentOutput.Info + cp);
                }
                catch (Exception ex) { Catch.Log("AgentEngine.Checkpoint", ex); }
            }

            if (messages == null)
                messages = new List<ChatMessage>();
            var selectedTools = SelectTaskTools(GetAgentTools(), prompt);
            if (messages.Count == 0 || messages[0].Role != "system")
            {
                string sys = BuildSystemPrompt(selectedTools);
                ServerLog.Write("LLM", "system_prompt bytes=" + sys.Length + " ~tokens=" + ((sys.Length + 3) / 4));
                messages.Insert(0, new ChatMessage { Role = "system", Content = sys });
            }
            else messages[0].Content = BuildSystemPrompt(selectedTools);
            string userPrompt = BuildUserPrompt(prompt);
            messages.Add(new ChatMessage { Role = "user", Content = userPrompt, Attachments = attachments });

            var client = new LLMClient(sessionId);
            List<AgentProfile> profiles = App.Agents?.GetProfiles() ?? new List<AgentProfile>();
            // Try the active profile first; the rest are fallbacks for transient errors.
            string activeId = App.Agents?.ActiveAgentId;
            // Local servers must be selected explicitly, not contacted as automatic fallbacks.
            profiles.RemoveAll(p => p.Id != activeId &&
                (string.Equals(p.Type, "local", StringComparison.OrdinalIgnoreCase) || AgentProfile.IsLocalUrl(p.Base)));
            if (!string.IsNullOrEmpty(activeId))
            {
                int ai = profiles.FindIndex(p => p.Id == activeId);
                if (ai > 0)
                {
                    var active = profiles[ai];
                    profiles.RemoveAt(ai);
                    profiles.Insert(0, active);
                }
            }

            try
            {
                long totalSentBytes = 0;
                long toolCalls = 0;
                string previousSignature = null;
                bool previousSucceeded = false;
                var signatureCount = new Dictionary<string, int>(StringComparer.Ordinal);
                const int maxSignatureRepeats = 4;
                bool summaryDone = false;
                var unfinishedLibraries = new HashSet<string>(StringComparer.Ordinal);
                bool completionReminderSent = false;
                var agentTools = selectedTools;
                ServerLog.Write("LLM", "run started; task tools=" + agentTools.Count + "; request=" + LLMClient.Truncate(prompt, 500));

                for (int i = 0; i < MaxIterations; i++)
                {
                    ct.ThrowIfCancellationRequested();

                    // Only old text can benefit from summarization; images and the base prompt cannot.
                    if (!summaryDone && MCPSettings.ContextSummary && SummarizableHistoryChars(messages, 10) > SummaryThresholdBytes)
                    {
                        summaryDone = true;
                        await TrySummarizeHistoryAsync(messages, keepRecent: 10, ct);
                    }
                    CompactMessages(messages);

                    // Stream the model's answer text live (first token arrives fast, stop
                    // works mid-token). On a transient provider error, fall back to the
                    // next configured profile; a fresh assembler discards partial output.
                    LLMChatResult result = null;
                    StreamAssembler stream = null;
                    for (int pi = 0; pi < profiles.Count; pi++)
                    {
                        AgentProfile p = profiles[pi];
                        stream = new StreamAssembler(output);
                        totalSentBytes += MessagesBytes(messages) + ToolCatalogBytes(agentTools);
                        result = await client.ChatStreamAsync(p, messages, agentTools, ct,
                            stream.AppendAsync, stream.AppendReasoningAsync);
                        if (result.Error == null) break;
                        ServerLog.Write("LLM", "provider " + p.Name + " failed: " + result.Error);
                        if (pi > 0 || profiles.Count > 1)
                            await output(AgentOutput.Info + "Provider '" + p.Name + "' failed: " + LLMClient.Truncate(result.Error, 300));
                    }
                    if (result == null || result.Error != null)
                    {
                        await output(AgentOutput.Error + "LLM error: " + (result?.Error ?? "no provider configured"));
                        return;
                    }

                    var msg = result.Message;
                    messages.Add(msg);

                    if (msg.ToolCalls == null || msg.ToolCalls.Count == 0)
                    {
                        await stream.FinishAsync();
                        if (unfinishedLibraries.Count > 0 && !completionReminderSent)
                        {
                            completionReminderSent = true;
                            ServerLog.Write("LLM", "completion check: library containers still unpopulated: " + string.Join(", ", unfinishedLibraries));
                            messages.Add(new ChatMessage { Role = "system", Content = "Completion check: this run created/opened library containers but no successful population call has followed for: " +
                                string.Join(", ", unfinishedLibraries) + ". Continue the requested symbol/footprint creation using verified data, or state the concrete blocker. Do not equate file creation with component creation or claim unverified success." });
                            continue;
                        }
                        // Plans from providers without text streaming still belong in details.
                        if (!stream.StreamedAny && !string.IsNullOrEmpty(msg.Content))
                        {
                            SplitPlan(msg.Content, out string planText, out string answerText);
                            if (!string.IsNullOrEmpty(planText))
                                await output(AgentOutput.Plan + planText);
                        }
                        SplitPlan(msg.Content ?? "", out string finalPlan, out string finalAnswer);
                        ServerLog.Write("LLM", "run finished; tool_calls=" + toolCalls + "; final=" + LLMClient.Truncate(finalAnswer, 1000));
                        if (!string.IsNullOrWhiteSpace(finalAnswer))
                            await output(AgentOutput.Final + finalAnswer.Trim());
                        else
                            await output(AgentOutput.Error + "The model returned no final answer.");
                        await output(AgentOutput.Info + SummaryLine(i, toolCalls, totalSentBytes));
                        return;
                    }

                    // Flush whatever plan/answer/reasoning the model already streamed
                    // before its tool calls so the panel shows it (it was dropped before).
                    await stream.FinishAsync();

                    // --- loop guards and step lines (sequential, before execution) ---
                    foreach (var call in msg.ToolCalls)
                    {
                        string args = LLMClient.Truncate(call.FunctionArguments ?? "", 200);
                        await output(AgentOutput.Step + call.FunctionName + "(" + args + ")");
                    }
                    // Calls may depend on prior edits or change the focused document.
                    // Execute in the model's order and stop the batch after a failure.
                    bool batchFailed = false;
                    var renderedPages = new List<ChatAttachment>();
                    foreach (var call in msg.ToolCalls)
                    {
                        if (ct.IsCancellationRequested)
                        {
                            CloseOutToolCalls(messages, msg);
                            ct.ThrowIfCancellationRequested();
                        }
                        var tool = MCPToolRegistry.GetTool(call.FunctionName);
                        string signature = call.FunctionName + "|" + (call.FunctionArguments ?? "");
                        ToolResult tr;
                        if (batchFailed) tr = ToolResult.Failure("Skipped because an earlier tool call failed; inspect the design before retrying.");
                        else if (previousSucceeded && signature == previousSignature)
                            tr = ToolResult.Failure("This exact call already succeeded and its result is immediately above. Use that result and advance to the next unfinished step; change arguments only if different data is needed.");
                        else if (tool == null)
                        {
                            agentTools = GetAgentTools();
                            messages[0].Content = BuildSystemPrompt(agentTools);
                            tr = ToolResult.Failure("unknown tool '" + call.FunctionName + "'; the full tool catalog is available on the next request.");
                        }
                        else if (tool.RequiresApproval && !await ApprovalBroker.ShouldApprove(call.FunctionName, call.FunctionArguments ?? ""))
                            tr = ToolResult.Failure("call to destructive tool '" + call.FunctionName + "' was not approved");
                        else
                        {
                            try
                            {
                                var args = ParseArguments(call.FunctionArguments);
                                var toolTimer = System.Diagnostics.Stopwatch.StartNew();
                                tr = await Task.Run(() => tool.Handler(args), ct);
                                ServerLog.Write("LLM", "tool completed: " + call.FunctionName + "; ms=" + toolTimer.ElapsedMilliseconds + "; error=" + tr.IsError);
                                if (!tr.IsError && call.FunctionName == "skill_read")
                                {
                                    string skillNames = args.ContainsKey("name") ? Convert.ToString(args["name"]) : "";
                                    var requiredTools = AgentSkills.ToolsForSkills(skillNames);
                                    var expanded = GetAgentTools().Where(t => agentTools.Any(a => a.Name == t.Name) || requiredTools.Contains(t.Name)).ToList();
                                    if (expanded.Count != agentTools.Count)
                                    {
                                        agentTools = expanded;
                                        messages[0].Content = BuildSystemPrompt(agentTools);
                                    }
                                }
                            }
                            catch (OperationCanceledException) { CloseOutToolCalls(messages, msg); throw; }
                            catch (Exception ex) { tr = ToolResult.Failure("Error: " + ex.Message); }
                        }
                        var toolResult = tr;
                        previousSignature = signature;
                        previousSucceeded = !tr.IsError;
                        if (!tr.IsError)
                        {
                            if (call.FunctionName == "create_sch_library") unfinishedLibraries.Add("schematic symbol");
                            if (call.FunctionName == "create_pcb_library") unfinishedLibraries.Add("PCB footprint");
                            if (call.FunctionName == "sch_lib_add_symbol" || call.FunctionName == "sch_lib_apply_pin_data") unfinishedLibraries.Remove("schematic symbol");
                            if (call.FunctionName == "pcb_lib_create_footprint" || call.FunctionName == "pcb_lib_add_pads" || call.FunctionName == "pcb_lib_generate_footprint") unfinishedLibraries.Remove("PCB footprint");
                        }
                        if (tr.IsError && !IsIndependentRead(call.FunctionName)) batchFailed = true;
                        string resultText = toolResult.ToString();
                        resultText = AddLibraryNextStep(call.FunctionName, resultText, toolResult.IsError);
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
                        if (!toolResult.IsError && (call.FunctionName == "pdf_render_page" || call.FunctionName == "pcb_capture_screenshot"))
                        {
                            try
                            {
                                var rendered = Newtonsoft.Json.Linq.JObject.Parse(resultText);
                                string path = (string)(rendered["imagePath"] ?? rendered["file_path"]);
                                if (!string.IsNullOrEmpty(path) && System.IO.File.Exists(path))
                                    renderedPages.Add(new ChatAttachment { Name = call.FunctionName == "pdf_render_page" ? "PDF page " + rendered["page"] + " region " + rendered["region"] : "Altium editor screenshot", FilePath = path, MediaType = "image/png" });
                            }
                            catch (Exception ex) { Catch.Log(ex); }
                        }

                        // Stop early when the exact same tool call keeps failing, even if the
                        // model interleaves other calls between retries.
                        if (toolResult.IsError)
                        {
                            signatureCount.TryGetValue(signature, out int n);
                            n++;
                            signatureCount[signature] = n;
                            if (n >= maxSignatureRepeats)
                            {
                                await output(AgentOutput.Error + "Tool '" + call.FunctionName + "' failed " + n +
                                    " times with the same arguments (" + LLMClient.Truncate(call.FunctionArguments ?? "", 150) +
                                    "). Stopping to avoid burning iterations. The last error was: " + LLMClient.Truncate(OneLineOf(resultText), 400));
                                CloseOutToolCalls(messages, msg);
                                return;
                            }
                        }
                    }
                    if (renderedPages.Count > 0)
                        messages.Add(new ChatMessage { Role = "user", Content = "Rendered document/editor images requested by the assistant. Inspect these images as evidence.", Attachments = renderedPages });
                    toolCalls += msg.ToolCalls.Count;
                }

                messages.Add(new ChatMessage { Role = "user", Content = "The tool iteration limit has been reached. Do not call any more tools. Briefly report what was completed, what remains, and any errors, without claiming unfinished work succeeded." });
                LLMChatResult finalResult = null;
                foreach (var p in profiles)
                {
                    finalResult = await client.ChatStreamAsync(p, messages, null, ct, null);
                    if (finalResult != null && finalResult.Error == null) break;
                }
                if (finalResult?.Error == null && !string.IsNullOrWhiteSpace(finalResult?.Message?.Content))
                {
                    messages.Add(finalResult.Message);
                    SplitPlan(finalResult.Message.Content ?? "", out string finalPlan, out string finalAnswer);
                    if (!string.IsNullOrWhiteSpace(finalAnswer))
                        await output(AgentOutput.Final + finalAnswer.Trim());
                    else
                        await output(AgentOutput.Error + "The model returned no final answer.");
                }
                else
                    await output(AgentOutput.Error + "The agent reached the tool iteration limit before completing the task. Review the steps above for completed work and errors.");
            }
            catch (OperationCanceledException)
            {
                ServerLog.Write("LLM", "run cancelled by user; unfinished tool work may remain");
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
                    Content = "Error: agent stopped before completing this call; inspect the design before retrying."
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
            catch (Exception ex)
            {
                throw new ArgumentException("Invalid tool arguments: expected a JSON object.", ex);
            }
        }

        private static string BuildUserPrompt(string prompt)
        {
            return prompt + "\n\n(Response language: use the language of the user's request above, " +
                "for every response. An English request requires English responses; a Russian request requires Russian responses. " +
                "Apply this to clarification questions, progress updates, plans and the final answer. " +
                "Do not inherit the response language from earlier messages, summaries, memory, tool results, " +
                "file names or quoted text. Reply briefly.)";
        }

        private static string OneLineOf(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return text.Replace("\r\n", " ").Replace("\n", " ");
        }

        /// <summary>
        /// Turns a stream of LLM text deltas into plan/answer output lines, and LLM
        /// reasoning deltas into reasoning lines. Delimits on newlines so @@PLAN@@-prefixed
        /// lines are routed to the plan card and the rest to the answer bubble; the answer
        /// is flushed in chunks for smooth pacing. The full accumulated text is returned by
        /// the client for the conversation history.
        /// </summary>
        private sealed class StreamAssembler
        {
            private readonly Func<string, Task> _output;
            private readonly StringBuilder _lineBuf = new StringBuilder();
            private readonly StringBuilder _answerBuf = new StringBuilder();
            private readonly StringBuilder _planBuf = new StringBuilder();
            private readonly StringBuilder _reasoningBuf = new StringBuilder();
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

            /// <summary>Appends an LLM reasoning delta as reasoning-section lines.</summary>
            public async Task AppendReasoningAsync(string delta)
            {
                if (string.IsNullOrEmpty(delta)) return;
                _reasoningBuf.Append(delta);
                string s = _reasoningBuf.ToString();
                int lastNl = s.LastIndexOf('\n');
                if (lastNl < 0) return;
                string complete = s.Substring(0, lastNl);
                _reasoningBuf.Clear();
                _reasoningBuf.Append(s.Substring(lastNl + 1));
                foreach (string rawLine in complete.Replace("\r\n", "\n").Split('\n'))
                {
                    if (rawLine.Trim().Length > 0)
                        await _output(AgentOutput.Reasoning + rawLine);
                }
                StreamedAny = true;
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
                if (_reasoningBuf.Length > 0)
                {
                    string rem = _reasoningBuf.ToString();
                    _reasoningBuf.Clear();
                    foreach (string rawLine in rem.Replace("\r\n", "\n").Split('\n'))
                    {
                        if (rawLine.Trim().Length > 0)
                            await _output(AgentOutput.Reasoning + rawLine);
                    }
                }
            }
        }
    }
}
