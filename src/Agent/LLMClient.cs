using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AI.Assistant
{
    public class ToolCallInfo
    {
        public string Id { get; set; }
        public string FunctionName { get; set; }
        public string FunctionArguments { get; set; }
    }

    public class ChatMessage
    {
        public string Role { get; set; }
        public string Content { get; set; }
        public string ToolCallId { get; set; }
        public List<ToolCallInfo> ToolCalls { get; set; }
        public List<ChatAttachment> Attachments { get; set; }

        internal JToken ContentJson(bool anthropic)
        {
            if (Role != "user" || Attachments == null || Attachments.Count == 0) return new JValue(Content ?? "");
            var blocks = new JArray();
            if (!string.IsNullOrWhiteSpace(Content)) blocks.Add(new JObject { ["type"] = "text", ["text"] = Content });
            foreach (var attachment in Attachments)
            {
                if (attachment.IsPdf)
                {
                    bool renderAvailable = attachment.PdfPageImages != null && attachment.PdfPageImages.Count > 0 &&
                        attachment.PdfPageImages.All(File.Exists);
                    blocks.Add(new JObject { ["type"] = "text", ["text"] = "PDF: " + attachment.Name +
                        "; local path: " + attachment.FilePath + "; pages: " + attachment.PdfPageCount +
                        ". Use pdf_render_page with this path to inspect other pages or enlarge a region.\n" + attachment.Text });
                    if (renderAvailable)
                    {
                        for (int page = 0; page < attachment.PdfPageImages.Count; page++)
                        {
                            blocks.Add(new JObject { ["type"] = "text", ["text"] = "PDF page " + (page + 1) + " overview:" });
                            blocks.Add(new ChatAttachment { Name = attachment.Name + " page " + (page + 1),
                                FilePath = attachment.PdfPageImages[page], MediaType = "image/png" }.ToBlock(anthropic));
                        }
                        if (attachment.PdfPageImages.Count < attachment.PdfPageCount)
                            blocks.Add(new JObject { ["type"] = "text", ["text"] = "Only the first " + attachment.PdfPageImages.Count +
                                " page images are shown. Remaining pages require pdf_render_page; do not claim they were inspected." });
                    }
                    else
                    {
                        blocks.Add(new JObject { ["type"] = "text", ["text"] = "Page rendering unavailable: " + (attachment.PdfRenderError ?? "page images missing or not rendered") +
                            ". Original PDF follows; provider must support native PDF. Do not claim visual inspection without it." });
                        blocks.Add(attachment.ToBlock(anthropic));
                    }
                }
                else blocks.Add(attachment.ToBlock(anthropic));
            }
            return blocks;
        }

        public JObject ToJson()
        {
            var obj = new JObject { ["role"] = Role, ["content"] = ContentJson(false) };
            if (Role == "tool")
            {
                obj["tool_call_id"] = ToolCallId;
            }
            else if (ToolCalls != null && ToolCalls.Count > 0)
            {
                var arr = new JArray();
                foreach (var tc in ToolCalls)
                {
                    arr.Add(new JObject
                    {
                        ["id"] = tc.Id,
                        ["type"] = "function",
                        ["function"] = new JObject
                        {
                            ["name"] = tc.FunctionName,
                            ["arguments"] = tc.FunctionArguments ?? ""
                        }
                    });
                }
                obj["tool_calls"] = arr;
            }
            return obj;
        }
    }

    public class LLMChatResult
    {
        public ChatMessage Message { get; set; }
        public string Error { get; set; }
    }

    public class LLMClient
    {
        private static readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
        private readonly string _sessionId;

        public LLMClient(string sessionId = null)
        {
            _sessionId = string.IsNullOrEmpty(sessionId) ? Guid.NewGuid().ToString("N") : sessionId;
        }

        private void AddOpenCodeSession(HttpRequestMessage request, AgentProfile profile)
        {
            if (Uri.TryCreate(profile.Base, UriKind.Absolute, out var uri) &&
                string.Equals(uri.Host, "opencode.ai", StringComparison.OrdinalIgnoreCase) &&
                uri.AbsolutePath.StartsWith("/zen/go/", StringComparison.OrdinalIgnoreCase))
                request.Headers.TryAddWithoutValidation("x-opencode-session", _sessionId);
        }

        public async Task<LLMChatResult> ChatAsync(List<ChatMessage> messages, List<MCPTool> tools, CancellationToken ct)
        {
            var profile = App.Agents?.Active;
            if (profile == null)
                return new LLMChatResult { Error = "No active agent provider configured" };

            return await ChatAsync(profile, messages, tools, ct);
        }

        /// <summary>Non-streaming chat against a specific profile (used by context summarization and fallback).</summary>
        public async Task<LLMChatResult> ChatAsync(AgentProfile profile, List<ChatMessage> messages, List<MCPTool> tools, CancellationToken ct)
        {
            if (profile == null)
                return new LLMChatResult { Error = "No active agent provider configured" };

            return string.Equals(profile.Type, "anthropic", StringComparison.OrdinalIgnoreCase)
                ? await ChatAnthropicAsync(profile, messages, tools, ct)
                : await ChatOpenAIAsync(profile, messages, tools, ct);
        }

        /// <summary>
        /// Chat completion with real token streaming for OpenAI-compatible providers.
        /// Text deltas are delivered to <paramref name="onText"/> as they arrive; the
        /// full accumulated assistant message (including tool calls) is returned when
        /// the stream ends. Reasoning deltas (reasoning_content) are delivered to
        /// <paramref name="onReasoning"/> when supplied. Cancelling <paramref name="ct"/>
        /// aborts the in-flight HTTP request, so "stop" works mid-generation.
        /// </summary>
        public async Task<LLMChatResult> ChatStreamAsync(List<ChatMessage> messages, List<MCPTool> tools, CancellationToken ct,
            Func<string, Task> onText, Func<string, Task> onReasoning = null)
        {
            var profile = App.Agents?.Active;
            if (profile == null)
                return new LLMChatResult { Error = "No active agent provider configured" };

            return await ChatStreamAsync(profile, messages, tools, ct, onText, onReasoning);
        }

        /// <summary>Streaming chat against a specific profile (used for provider fallback).</summary>
        public async Task<LLMChatResult> ChatStreamAsync(AgentProfile profile, List<ChatMessage> messages, List<MCPTool> tools,
            CancellationToken ct, Func<string, Task> onText, Func<string, Task> onReasoning = null)
        {
            if (profile == null)
                return new LLMChatResult { Error = "No active agent provider configured" };

            if (string.Equals(profile.Type, "anthropic", StringComparison.OrdinalIgnoreCase))
                return onText != null
                    ? await ChatAnthropicStreamAsync(profile, messages, tools, ct, onText)
                    : await ChatAnthropicAsync(profile, messages, tools, ct);

            return onText != null
                ? await ChatOpenAIStreamAsync(profile, messages, tools, ct, onText, onReasoning)
                : await ChatOpenAIAsync(profile, messages, tools, ct);
        }

        private async Task<LLMChatResult> ChatOpenAIStreamAsync(AgentProfile profile, List<ChatMessage> messages, List<MCPTool> tools, CancellationToken ct, Func<string, Task> onText, Func<string, Task> onReasoning)
        {
            try
            {
                string url = profile.Base.TrimEnd('/') + "/chat/completions";
                var body = new JObject
                {
                    ["model"] = profile.Model,
                    ["stream"] = true,
                    ["messages"] = new JArray()
                };
                foreach (var m in messages) ((JArray)body["messages"]).Add(m.ToJson());

                if (tools != null && tools.Count > 0)
                {
                    var arr = new JArray();
                    foreach (var t in tools)
                    {
                        arr.Add(new JObject
                        {
                            ["type"] = "function",
                            ["function"] = new JObject
                            {
                                ["name"] = t.Name,
                                ["description"] = t.Description ?? "",
                                ["parameters"] = t.InputSchema ?? new JObject
                                {
                                    ["type"] = "object",
                                    ["properties"] = new JObject(),
                                    ["required"] = new JArray()
                                }
                            }
                        });
                    }
                    body["tools"] = arr;
                    body["tool_choice"] = "auto";
                    body["max_tokens"] = 8192;
                }

                Log("stream -> " + url + " model=" + profile.Model + " msgs=" + messages.Count + " tools=" + (tools?.Count ?? 0));

                var contentSb = new StringBuilder();
                var reasoningSb = new StringBuilder();
                var toolCalls = new Dictionary<int, ToolCallInfo>();
                bool completed = false;
                string finishReason = null;
                var elapsed = System.Diagnostics.Stopwatch.StartNew();

                using (var req = new HttpRequestMessage(HttpMethod.Post, url))
                {
                    req.Content = new StringContent(body.ToString(Formatting.None), Encoding.UTF8, "application/json");
                    string bearer = await ResolveBearerAsync(profile).ConfigureAwait(false);
                    if (!string.IsNullOrEmpty(bearer))
                        req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + bearer);
                    AddGoogleQuotaProject(req, profile);
                    AddOpenCodeSession(req, profile);

                    using (HttpResponseMessage resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                    {
                        if (!resp.IsSuccessStatusCode)
                        {
                            string errBody = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                            return new LLMChatResult { Error = $"HTTP {(int)resp.StatusCode}: {Truncate(errBody, 400)}" };
                        }

                        using (Stream stream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var reader = new StreamReader(stream, Encoding.UTF8))
                        using (ct.Register(() => { try { stream.Dispose(); } catch (Exception ex) { Catch.Log("ChatStream.Cancel", ex); } }))
                        {
                            // Aborting the underlying stream breaks the pending read, which
                            // turns a cancellation into a fast OperationCanceledException.
                            string line;
                            while ((line = await ReadStreamLineAsync(reader, stream, ct).ConfigureAwait(false)) != null)
                            {
                                if (!line.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) continue;
                                string data = line.Substring(5).Trim();
                                if (data == "[DONE]") { completed = true; break; }

                                JObject chunk;
                                try { chunk = JObject.Parse(data); }
                                catch (Exception ex) { throw new InvalidDataException("Invalid provider stream JSON; partial response was discarded.", ex); }
                                if (chunk["error"] != null) throw new InvalidDataException("Provider stream error: " + Truncate(chunk["error"].ToString(), 400));

                                var choice = chunk["choices"] is JArray choices && choices.Count > 0 ? choices[0] : null;
                                if (choice == null) continue;
                                if (choice["finish_reason"]?.Type == JTokenType.String)
                                {
                                    finishReason = (string)choice["finish_reason"];
                                    completed = true;
                                }
                                var delta = choice["delta"];
                                if (delta == null) continue;

                                string content = delta["content"]?.Value<string>();
                                if (!string.IsNullOrEmpty(content))
                                {
                                    contentSb.Append(content);
                                    await onText(content);
                                }

                                string reasoning = delta["reasoning_content"]?.Value<string>();
                                if (!string.IsNullOrEmpty(reasoning))
                                {
                                    reasoningSb.Append(reasoning);
                                    if (onReasoning != null)
                                    {
                                        try { await onReasoning(reasoning); }
                                        catch (Exception ex) { Catch.Log("ChatStream.Reasoning", ex); }
                                    }
                                }

                                if (delta["tool_calls"] is JArray tcs)
                                {
                                    foreach (var tc in tcs)
                                    {
                                        int idx = tc["index"]?.Value<int>() ?? 0;
                                        if (!toolCalls.TryGetValue(idx, out ToolCallInfo slot))
                                        {
                                            slot = new ToolCallInfo();
                                            toolCalls[idx] = slot;
                                        }
                                        if (slot.Id == null) slot.Id = tc["id"]?.Value<string>();
                                        if (slot.FunctionName == null) slot.FunctionName = tc["function"]?["name"]?.Value<string>();
                                        JToken argTok = tc["function"]?["arguments"];
                                        if (argTok != null)
                                        {
                                            // Some providers send `arguments` as a complete JSON object
                                            // in a single chunk rather than a string fragment.
                                            string argDelta = argTok.Type == JTokenType.String
                                                ? argTok.Value<string>()
                                                : argTok.ToString(Formatting.None);
                                            if (!string.IsNullOrEmpty(argDelta))
                                                slot.FunctionArguments = (slot.FunctionArguments ?? "") + argDelta;
                                        }
                                    }
                                }
                            }
                        }
                    }
                }

                if (ct.IsCancellationRequested)
                    ct.ThrowIfCancellationRequested();
                Log("stream completed in " + elapsed.ElapsedMilliseconds + " ms; finish=" + (finishReason ?? "[DONE]/EOF") +
                    "; content_chars=" + contentSb.Length + "; reasoning_chars=" + reasoningSb.Length + "; tool_calls=" + toolCalls.Count);
                string streamError = ValidateStreamCompletion(completed, finishReason);
                if (streamError != null) return new LLMChatResult { Error = streamError };

                string assistantContent = contentSb.ToString();

                var result = new ChatMessage { Role = "assistant", Content = assistantContent };
                if (toolCalls.Count > 0)
                {
                    result.ToolCalls = new List<ToolCallInfo>();
                    foreach (var kvp in toolCalls.OrderBy(k => k.Key))
                    {
                        var tc = kvp.Value;
                        if (string.IsNullOrEmpty(tc.Id)) tc.Id = "call_" + kvp.Key;
                        if (string.IsNullOrEmpty(tc.FunctionArguments)) tc.FunctionArguments = "{}";
                        result.ToolCalls.Add(tc);
                        Log("tool_call(stream) " + tc.FunctionName + "(" + Truncate(tc.FunctionArguments, 300) + ")");
                    }
                }
                else if (string.IsNullOrEmpty(result.Content))
                {
                    Log("response empty (no content, no tool_calls)");
                }
                return CompleteResponse(result);
            }
            catch (OperationCanceledException)
            {
                if (ct.IsCancellationRequested) throw;
                return new LLMChatResult { Error = "Provider request timed out; the user did not cancel the run." };
            }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested)
                    throw new OperationCanceledException(ct);
                Log("stream error " + ex.Message);
                return new LLMChatResult { Error = ex.Message };
            }
        }

        private static string ValidateStreamCompletion(bool completed, string finishReason)
        {
            if (!completed) return "Provider stream ended without a completion marker; partial response was discarded.";
            if (finishReason == "length" || finishReason == "max_tokens") return "Provider output limit reached; partial tool arguments were not executed. Reduce the requested batch size.";
            if (finishReason == "content_filter" || finishReason == "refusal") return "Provider declined the response; no tool calls were executed.";
            return null;
        }

        private static LLMChatResult CompleteResponse(ChatMessage message)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var call in message.ToolCalls ?? new List<ToolCallInfo>())
            {
                if (string.IsNullOrWhiteSpace(call.FunctionName) || string.IsNullOrWhiteSpace(call.Id) || !ids.Add(call.Id))
                    return new LLMChatResult { Error = "Provider returned an invalid tool name or duplicate/missing call ID; no calls were executed." };
                try { JObject.Parse(string.IsNullOrWhiteSpace(call.FunctionArguments) ? "{}" : call.FunctionArguments); }
                catch (Exception ex)
                {
                    return new LLMChatResult { Error = "Provider returned invalid JSON tool arguments; the entire call batch was discarded: " + ex.Message };
                }
            }
            return new LLMChatResult { Message = message };
        }

        private static async Task<string> ReadStreamLineAsync(StreamReader reader, Stream stream, CancellationToken ct)
        {
            using (var idle = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                Task<string> read = reader.ReadLineAsync();
                Task delay = Task.Delay(TimeSpan.FromSeconds(90), idle.Token);
                if (await Task.WhenAny(read, delay).ConfigureAwait(false) == read)
                {
                    idle.Cancel();
                    return await read.ConfigureAwait(false);
                }
                stream.Dispose();
                try { await read.ConfigureAwait(false); } catch { }
                ct.ThrowIfCancellationRequested();
                throw new TimeoutException("Provider stream was idle for 90 seconds; partial response was discarded.");
            }
        }

        private async Task<LLMChatResult> ChatOpenAIAsync(AgentProfile profile, List<ChatMessage> messages, List<MCPTool> tools, CancellationToken ct)
        {
            try
            {
                string url = profile.Base.TrimEnd('/') + "/chat/completions";
                bool isLocal = AgentProfile.IsLocalUrl(profile.Base);
                var body = new JObject
                {
                    ["model"] = profile.Model,
                    ["messages"] = new JArray()
                };
                foreach (var m in messages) ((JArray)body["messages"]).Add(m.ToJson());

                if (tools != null && tools.Count > 0)
                {
                    var arr = new JArray();
                    foreach (var t in tools)
                    {
                        arr.Add(new JObject
                        {
                            ["type"] = "function",
                            ["function"] = new JObject
                            {
                                ["name"] = t.Name,
                                ["description"] = t.Description ?? "",
                                ["parameters"] = t.InputSchema ?? new JObject
                                {
                                    ["type"] = "object",
                                    ["properties"] = new JObject(),
                                    ["required"] = new JArray()
                                }
                            }
                        });
                    }
                    body["tools"] = arr;
                    body["tool_choice"] = "auto";
                    if (isLocal)
                    {
                        body["temperature"] = 0.3;
                        body["top_p"] = 0.9;
                    }
                    body["max_tokens"] = 8192;
                    LogRequestSize("openai", body, "msgs=" + messages.Count + " tools=" + tools.Count);
                }
                else
                {
                    LogRequestSize("openai", body, "msgs=" + messages.Count + " tools=0");
                }

                Log("req -> " + url + " model=" + profile.Model + " msgs=" + messages.Count + " tools=" + (tools?.Count ?? 0));

                string bearer = await ResolveBearerAsync(profile).ConfigureAwait(false);
                HttpResult call = await PostWithRetryAsync(url, body, req =>
                {
                    if (!string.IsNullOrEmpty(bearer))
                        req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + bearer);
                    AddGoogleQuotaProject(req, profile);
                    AddOpenCodeSession(req, profile);
                }, ct).ConfigureAwait(false);

                if (call.Error != null)
                {
                    string error = call.Error;
                    string models = await TryListLocalModelsAsync(profile.Base).ConfigureAwait(false);
                    if (models != null)
                        error += "\nAvailable local models: " + models;
                    return new LLMChatResult { Error = error };
                }

                var json = JObject.Parse(call.Raw);
                var choice = json["choices"] is JArray choices && choices.Count > 0 ? choices[0] : null;
                if (choice == null)
                    return new LLMChatResult { Error = "No choices in LLM response" };
                string completionError = ValidateStreamCompletion(true, (string)choice["finish_reason"]);
                if (completionError != null) return new LLMChatResult { Error = completionError };

                var message = choice["message"];
                if (message == null)
                    return new LLMChatResult { Error = "No message in LLM response" };

                string content = message["content"]?.Value<string>() ?? "";

                var result = new ChatMessage
                {
                    Role = message["role"]?.Value<string>() ?? "assistant",
                    Content = content
                };

                if (message["tool_calls"] is JArray calls && calls.Count > 0)
                {
                    result.ToolCalls = new List<ToolCallInfo>();
                    int n = 0;
                    foreach (var tc in calls)
                    {
                        JToken argsTok = tc["function"]?["arguments"];
                        string args = null;
                        if (argsTok != null)
                            args = argsTok.Type == JTokenType.String
                                ? argsTok.Value<string>()
                                : argsTok.ToString(Formatting.None);
                        string name = tc["function"]?["name"]?.Value<string>();
                        string id = tc["id"]?.Value<string>();
                        if (string.IsNullOrEmpty(id))
                            id = "call_" + n;
                        result.ToolCalls.Add(new ToolCallInfo
                        {
                            Id = id,
                            FunctionName = name,
                            FunctionArguments = args
                        });
                        n++;
                        Log("tool_call " + name + "(" + Truncate(args ?? "", 300) + ")");
                    }
                }
                else if (string.IsNullOrEmpty(result.Content))
                {
                    Log("response empty (no content, no tool_calls)");
                }
                else
                {
                    var extracted = TryExtractToolCalls(result.Content, tools);
                    if (extracted.Count > 0)
                    {
                        result.ToolCalls = extracted;
                        foreach (var tc in extracted)
                            Log("tool_call(fallback) " + tc.FunctionName + "(" + Truncate(tc.FunctionArguments ?? "", 300) + ")");
                    }
                    else
                    {
                        Log("response text len=" + result.Content.Length);
                    }
                }

                return CompleteResponse(result);
            }
            catch (OperationCanceledException)
            {
                if (ct.IsCancellationRequested) throw;
                return new LLMChatResult { Error = "Provider request timed out; the user did not cancel the run." };
            }
            catch (Exception ex)
            {
                Log("error " + ex.Message);
                return new LLMChatResult { Error = ex.Message };
            }
        }

        private async Task<LLMChatResult> ChatAnthropicStreamAsync(AgentProfile profile, List<ChatMessage> messages, List<MCPTool> tools, CancellationToken ct, Func<string, Task> onText)
        {
            try
            {
                string url = profile.Base.TrimEnd('/') + "/v1/messages";

                string system = null;
                var msgs = BuildAnthropicMessages(messages, ref system);

                var body = new JObject
                {
                    ["model"] = profile.Model,
                    ["max_tokens"] = 8192,
                    ["stream"] = true,
                    ["messages"] = msgs
                };
                if (system != null)
                    body["system"] = system;
                if (tools != null && tools.Count > 0)
                {
                    var arr = new JArray();
                    foreach (var t in tools)
                    {
                        arr.Add(new JObject
                        {
                            ["name"] = t.Name,
                            ["description"] = t.Description ?? "",
                            ["input_schema"] = t.InputSchema ?? new JObject
                            {
                                ["type"] = "object",
                                ["properties"] = new JObject()
                            }
                        });
                    }
                    body["tools"] = arr;
                    body["tool_choice"] = new JObject { ["type"] = "auto" };
                    LogRequestSize("anthropic", body, "msgs=" + msgs.Count + " tools=" + tools.Count + " stream");
                }

                Log("stream -> " + url + " model=" + profile.Model + " msgs=" + messages.Count + " tools=" + (tools?.Count ?? 0));

                var contentSb = new StringBuilder();
                var toolCalls = new Dictionary<int, ToolCallInfo>();
                bool completed = false;
                string finishReason = null;

                using (var req = new HttpRequestMessage(HttpMethod.Post, url))
                {
                    req.Content = new StringContent(body.ToString(Formatting.None), Encoding.UTF8, "application/json");
                    if (!string.IsNullOrEmpty(profile.Key))
                        req.Headers.TryAddWithoutValidation("x-api-key", profile.Key);
                    req.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");

                    using (HttpResponseMessage resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                    {
                        if (!resp.IsSuccessStatusCode)
                        {
                            string errBody = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                            return new LLMChatResult { Error = $"HTTP {(int)resp.StatusCode}: {Truncate(errBody, 400)}" };
                        }

                        using (Stream stream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var reader = new StreamReader(stream, Encoding.UTF8))
                        using (ct.Register(() => { try { stream.Dispose(); } catch (Exception ex) { Catch.Log("ChatAnthropicStream.Cancel", ex); } }))
                        {
                            string eventType = null;
                            var dataSb = new StringBuilder();
                            string line;
                            while ((line = await ReadStreamLineAsync(reader, stream, ct).ConfigureAwait(false)) != null)
                            {
                                if (line.Length == 0)
                                {
                                    if (eventType != null && dataSb.Length > 0)
                                    {
                                        var ev = JObject.Parse(dataSb.ToString());
                                        if (eventType == "error") throw new InvalidDataException("Provider stream error: " + Truncate(dataSb.ToString(), 400));
                                        if (eventType == "message_delta") finishReason = (string)ev["delta"]?["stop_reason"];
                                        if (eventType == "message_stop") completed = true;
                                        await ProcessAnthropicEventAsync(eventType, dataSb.ToString(), contentSb, toolCalls, onText);
                                    }
                                    if (completed) break;
                                    eventType = null;
                                    dataSb.Clear();
                                    continue;
                                }
                                if (line.StartsWith("event:", StringComparison.Ordinal))
                                    eventType = line.Substring(6).Trim();
                                else if (line.StartsWith("data:", StringComparison.Ordinal))
                                    dataSb.Append(line.Substring(5).Trim());
                            }
                        }
                    }
                }

                if (ct.IsCancellationRequested)
                    ct.ThrowIfCancellationRequested();

                var result = new ChatMessage { Role = "assistant", Content = contentSb.ToString() };
                string streamError = ValidateStreamCompletion(completed, finishReason);
                if (streamError != null) return new LLMChatResult { Error = streamError };
                if (toolCalls.Count > 0)
                {
                    result.ToolCalls = new List<ToolCallInfo>();
                    foreach (var kvp in toolCalls.OrderBy(k => k.Key))
                    {
                        var tc = kvp.Value;
                        if (string.IsNullOrEmpty(tc.Id)) tc.Id = "call_" + kvp.Key;
                        if (string.IsNullOrEmpty(tc.FunctionArguments)) tc.FunctionArguments = "{}";
                        result.ToolCalls.Add(tc);
                        Log("tool_call(anthropic) " + tc.FunctionName + "(" + Truncate(tc.FunctionArguments, 300) + ")");
                    }
                }
                return CompleteResponse(result);
            }
            catch (OperationCanceledException)
            {
                if (ct.IsCancellationRequested) throw;
                return new LLMChatResult { Error = "Provider request timed out; the user did not cancel the run." };
            }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested)
                    throw new OperationCanceledException(ct);
                Log("anthropic stream error " + ex.Message);
                return new LLMChatResult { Error = ex.Message };
            }
        }

        private static async Task ProcessAnthropicEventAsync(string eventType, string data, StringBuilder contentSb,
            Dictionary<int, ToolCallInfo> toolCalls, Func<string, Task> onText)
        {
            try
            {
                JObject ev = JObject.Parse(data);
                switch (eventType)
                {
                    case "content_block_start":
                    {
                        int idx = ev["index"]?.Value<int>() ?? 0;
                        string type = ev["content_block"]?["type"]?.Value<string>();
                        if (type == "tool_use")
                        {
                            toolCalls[idx] = new ToolCallInfo
                            {
                                Id = ev["content_block"]?["id"]?.Value<string>(),
                                FunctionName = ev["content_block"]?["name"]?.Value<string>(),
                                FunctionArguments = ""
                            };
                        }
                        break;
                    }
                    case "content_block_delta":
                    {
                        var delta = ev["delta"];
                        if (delta == null) break;
                        string dType = delta["type"]?.Value<string>();
                        if (dType == "text_delta")
                        {
                            string text = delta["text"]?.Value<string>() ?? "";
                            if (text.Length > 0)
                            {
                                contentSb.Append(text);
                                if (onText != null)
                                {
                                    try { await onText(text); }
                                    catch (Exception ex) { Catch.Log("Anthropic.Delta", ex); }
                                }
                            }
                        }
                        else if (dType == "input_json_delta")
                        {
                            int idx = ev["index"]?.Value<int>() ?? 0;
                            if (toolCalls.TryGetValue(idx, out ToolCallInfo slot))
                            {
                                string partial = delta["partial_json"]?.Value<string>() ?? "";
                                slot.FunctionArguments = (slot.FunctionArguments ?? "") + partial;
                            }
                        }
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                Catch.Log("Anthropic.Event", ex);
            }
        }

        private static JArray BuildAnthropicMessages(List<ChatMessage> messages, ref string system)
        {
            var msgs = new JArray();
            foreach (var m in messages)
            {
                if (m.Role == "system")
                {
                    system = (system ?? "") + m.Content;
                    continue;
                }
                if (m.Role == "tool")
                {
                    var block = new JObject
                    {
                        ["type"] = "tool_result",
                        ["tool_use_id"] = m.ToolCallId,
                        ["content"] = m.Content ?? ""
                    };
                    // All results for one assistant batch belong in the same user turn.
                    var previous = msgs.Last as JObject;
                    var blocks = previous?["content"] as JArray;
                    if ((string)previous?["role"] == "user" && blocks != null &&
                        blocks.Count > 0 && (string)blocks[0]["type"] == "tool_result")
                        blocks.Add(block);
                    else msgs.Add(new JObject { ["role"] = "user", ["content"] = new JArray(block) });
                    continue;
                }
                if (m.Role == "assistant" && m.ToolCalls != null && m.ToolCalls.Count > 0)
                {
                    var blocks = new JArray();
                    if (!string.IsNullOrEmpty(m.Content))
                        blocks.Add(new JObject { ["type"] = "text", ["text"] = m.Content });
                    foreach (var tc in m.ToolCalls)
                    {
                        blocks.Add(new JObject
                        {
                            ["type"] = "tool_use",
                            ["id"] = tc.Id,
                            ["name"] = tc.FunctionName,
                            ["input"] = SafeJson(tc.FunctionArguments)
                        });
                    }
                    msgs.Add(new JObject { ["role"] = "assistant", ["content"] = blocks });
                    continue;
                }
                msgs.Add(new JObject { ["role"] = m.Role, ["content"] = m.ContentJson(true) });
            }
            return msgs;
        }

        private async Task<LLMChatResult> ChatAnthropicAsync(AgentProfile profile, List<ChatMessage> messages, List<MCPTool> tools, CancellationToken ct)
        {
            try
            {
                string url = profile.Base.TrimEnd('/') + "/v1/messages";

                string system = null;
                var msgs = BuildAnthropicMessages(messages, ref system);

                var body = new JObject
                {
                    ["model"] = profile.Model,
                    ["max_tokens"] = 8192,
                    ["messages"] = msgs
                };
                if (system != null)
                    body["system"] = system;

                if (tools != null && tools.Count > 0)
                {
                    var arr = new JArray();
                    foreach (var t in tools)
                    {
                        arr.Add(new JObject
                        {
                            ["name"] = t.Name,
                            ["description"] = t.Description ?? "",
                            ["input_schema"] = t.InputSchema ?? new JObject
                            {
                                ["type"] = "object",
                                ["properties"] = new JObject()
                            }
                        });
                    }
                    body["tools"] = arr;
                    body["tool_choice"] = new JObject { ["type"] = "auto" };
                    LogRequestSize("anthropic", body, "msgs=" + msgs.Count + " tools=" + tools.Count);
                }
                else
                {
                    LogRequestSize("anthropic", body, "msgs=" + msgs.Count + " tools=0");
                }

                HttpResult call = await PostWithRetryAsync(url, body, req =>
                {
                    if (!string.IsNullOrEmpty(profile.Key))
                        req.Headers.TryAddWithoutValidation("x-api-key", profile.Key);
                    req.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
                }, ct).ConfigureAwait(false);

                if (call.Error != null)
                    return new LLMChatResult { Error = call.Error };

                var json = JObject.Parse(call.Raw);
                string completionError = ValidateStreamCompletion(true, (string)json["stop_reason"]);
                if (completionError != null) return new LLMChatResult { Error = completionError };
                var result = new ChatMessage { Role = "assistant", Content = "" };
                if (json["content"] is JArray blocks2)
                {
                    var tcs = new List<ToolCallInfo>();
                    foreach (var b in blocks2)
                    {
                        string type = b["type"]?.Value<string>();
                        if (type == "text")
                            result.Content += b["text"]?.Value<string>() ?? "";
                        else if (type == "tool_use")
                        {
                            tcs.Add(new ToolCallInfo
                            {
                                Id = b["id"]?.Value<string>(),
                                FunctionName = b["name"]?.Value<string>(),
                                FunctionArguments = b["input"]?.ToString(Formatting.None) ?? "{}"
                            });
                        }
                    }
                    if (tcs.Count > 0)
                        result.ToolCalls = tcs;
                }
                return CompleteResponse(result);
            }
            catch (OperationCanceledException)
            {
                if (ct.IsCancellationRequested) throw;
                return new LLMChatResult { Error = "Provider request timed out; the user did not cancel the run." };
            }
            catch (Exception ex)
            {
                return new LLMChatResult { Error = ex.Message };
            }
        }

        private sealed class HttpResult
        {
            public string Raw { get; set; }
            public string Error { get; set; }
        }

        /// <summary>
        /// POSTs a JSON body to the given URL, retrying transient HTTP failures
        /// (5xx / 429) up to 3 times with a short backoff. Returns the raw response
        /// body or an error description. Shared by the OpenAI and Anthropic clients.
        /// </summary>
        private static async Task<HttpResult> PostWithRetryAsync(
            string url, JObject body, Action<HttpRequestMessage> configure, CancellationToken ct)
        {
            for (int attempt = 1; ; attempt++)
            {
                string raw;
                using (var req = new HttpRequestMessage(HttpMethod.Post, url))
                {
                    req.Content = new StringContent(body.ToString(Formatting.None), Encoding.UTF8, "application/json");
                    configure?.Invoke(req);
                    using (HttpResponseMessage resp = await _http.SendAsync(req, ct).ConfigureAwait(false))
                    {
                        raw = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);

                        if (resp.IsSuccessStatusCode)
                            return new HttpResult { Raw = raw };

                        int code = (int)resp.StatusCode;
                        bool transient = code >= 500 || code == 429;
                        if (transient && attempt < 3)
                        {
                            Log("retry " + attempt + " after HTTP " + code);
                        }
                        else
                        {
                            string error = $"HTTP {code}: {Truncate(raw, 400)}";
                            if (transient)
                                error += " (retried " + attempt + " times)";
                            Log("error " + error);
                            return new HttpResult { Error = error };
                        }
                    }
                }
                await Task.Delay(attempt * 1000, ct).ConfigureAwait(false);
            }
        }

        private static JToken SafeJson(string s)
        {
            try { return JToken.Parse(s); } catch { return new JObject(); }
        }

        private static async Task<string> TryListLocalModelsAsync(string baseUrl)
        {
            try
            {
                if (!AgentProfile.IsLocalUrl(baseUrl)) return null;

                string url = baseUrl.TrimEnd('/') + "/models";
                using (HttpResponseMessage resp = await _http.GetAsync(url).ConfigureAwait(false))
                {
                    if (!resp.IsSuccessStatusCode) return null;
                    string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    var json = JObject.Parse(body);
                    if (json["data"] is JArray arr)
                    {
                        var names = new List<string>();
                        foreach (var m in arr)
                        {
                            string id = m["id"]?.Value<string>();
                            if (id != null) names.Add(id);
                        }
                        return names.Count > 0 ? string.Join(", ", names) : null;
                    }
                }
            }
            catch (Exception ex) { Catch.Log(ex); }
            return null;
        }

        private static List<ToolCallInfo> TryExtractToolCalls(string content, List<MCPTool> tools)
        {
            var result = new List<ToolCallInfo>();
            if (string.IsNullOrWhiteSpace(content)) return result;

            string text = Regex.Replace(content, "```(?:json)?", "", RegexOptions.IgnoreCase).Trim();
            if (text.Length == 0) return result;

            var bodies = new List<string>();
            if (text.IndexOf("<tool_call>", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                foreach (Match mm in Regex.Matches(text, "<tool_call>\\s*(.*?)\\s*</tool_call>", RegexOptions.Singleline | RegexOptions.IgnoreCase))
                    bodies.Add(mm.Groups[1].Value.Trim());
            }
            else
            {
                int idx = 0;
                while (idx < text.Length)
                {
                    int start = text.IndexOf('{', idx);
                    if (start < 0) break;
                    int end = FindJsonEnd(text, start);
                    if (end < 0) break;
                    bodies.Add(text.Substring(start, end - start + 1));
                    idx = end + 1;
                }
            }

            int n = 0;
            foreach (var body in bodies)
            {
                try
                {
                    var obj = JObject.Parse(body);
                    string name = obj["name"]?.Value<string>();
                    if (string.IsNullOrEmpty(name)) continue;
                    if (tools != null && tools.Count > 0 && !tools.Exists(t => t.Name == name)) continue;
                    var args = obj["arguments"];
                    string argsStr = args == null ? "{}"
                        : (args.Type == JTokenType.String ? args.Value<string>() : args.ToString(Formatting.None));
                    result.Add(new ToolCallInfo { Id = "call_" + n, FunctionName = name, FunctionArguments = argsStr });
                    n++;
                }
                catch (Exception ex) { Catch.Log(ex); }
            }
            return result;
        }

        private static int FindJsonEnd(string text, int start)
        {
            int depth = 0;
            bool inString = false;
            bool escaped = false;
            for (int i = start; i < text.Length; i++)
            {
                char c = text[i];
                if (inString)
                {
                    if (escaped) escaped = false;
                    else if (c == '\\') escaped = true;
                    else if (c == '"') inString = false;
                    continue;
                }
                if (c == '"') inString = true;
                else if (c == '{') depth++;
                else if (c == '}') { depth--; if (depth == 0) return i; }
            }
            return -1;
        }

        public static string Truncate(string text, int max)
        {
            if (text == null) return "";
            return text.Length <= max ? text : text.Substring(0, max) + "...";
        }

        /// <summary>
        /// Returns the Authorization bearer token for a profile: an OAuth access token (refreshed
        /// from Google when expired) when the profile was connected via "Sign in with Google",
        /// otherwise the plain API key.
        /// </summary>
        private static void AddGoogleQuotaProject(HttpRequestMessage request, AgentProfile profile)
        {
            if (!profile.HasOAuth || !string.Equals(profile.Id, "google", StringComparison.OrdinalIgnoreCase)) return;
            string project = profile.OAuthProjectId ?? Environment.GetEnvironmentVariable("ALTIUM_AI_GOOGLE_PROJECT");
            if (!string.IsNullOrWhiteSpace(project)) request.Headers.TryAddWithoutValidation("x-goog-user-project", project.Trim());
        }

        /// <summary>Lists models visible to the credentials of the selected provider.</summary>
        public static async Task<List<string>> ListModelsAsync(AgentProfile profile)
        {
            if (profile == null || string.IsNullOrWhiteSpace(profile.Base))
                throw new InvalidOperationException("Enter a base URL first.");
            bool anthropic = string.Equals(profile.Type, "anthropic", StringComparison.OrdinalIgnoreCase);
            string endpoint = profile.Base.TrimEnd('/') + (anthropic ? "/v1/models?limit=1000" : "/models");
            string token = await ResolveBearerAsync(profile, false).ConfigureAwait(false);
            var models = new HashSet<string>(StringComparer.Ordinal);
            var cursors = new HashSet<string>(StringComparer.Ordinal);
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
            {
                while (true)
                {
                    using (var request = new HttpRequestMessage(HttpMethod.Get, endpoint))
                    {
                        if (!string.IsNullOrEmpty(token))
                        {
                            if (anthropic) request.Headers.TryAddWithoutValidation("x-api-key", token);
                            else request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                        }
                        if (anthropic) request.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
                        AddGoogleQuotaProject(request, profile);
                        using (var response = await _http.SendAsync(request, timeout.Token).ConfigureAwait(false))
                        {
                            if (!response.IsSuccessStatusCode)
                                throw new InvalidOperationException("Model list request failed (HTTP " + (int)response.StatusCode + "). Check the credentials and provider URL.");
                            var body = JObject.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                            var data = body["data"] as JArray ?? throw new InvalidOperationException("Provider returned an unsupported model list.");
                            foreach (var item in data)
                            {
                                string id = (string)item["id"];
                                if (!string.IsNullOrWhiteSpace(id)) models.Add(id);
                            }
                            string cursor = anthropic && (bool?)body["has_more"] == true ? (string)body["last_id"] : null;
                            if (string.IsNullOrEmpty(cursor)) break;
                            if (!cursors.Add(cursor)) throw new InvalidOperationException("Provider returned a repeated model list page.");
                            endpoint = profile.Base.TrimEnd('/') + "/v1/models?limit=1000&after_id=" + Uri.EscapeDataString(cursor);
                        }
                    }
                }
            }
            return models.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static async Task<string> ResolveBearerAsync(AgentProfile profile, bool persist = true)
        {
            if (!profile.HasOAuth)
                return profile.Key;

            if (string.IsNullOrEmpty(profile.OAuthAccessToken) ||
                profile.OAuthAccessTokenExpiry <= DateTime.UtcNow.AddMinutes(1))
            {
                try
                {
                    var fresh = await GoogleOAuth.RefreshAccessTokenAsync(
                        profile.OAuthClientId, profile.OAuthClientSecret, profile.OAuthRefreshToken, CancellationToken.None)
                        .ConfigureAwait(false);
                    profile.OAuthAccessToken = fresh.AccessToken;
                    profile.OAuthAccessTokenExpiry = fresh.ExpiresUtc;
                    if (persist) App.Agents?.PersistProfile(profile);
                }
                catch (Exception ex)
                {
                    Catch.Log("LLM.OAuthRefresh", ex);
                }
            }
            return profile.OAuthAccessToken;
        }

        private static void Log(string msg)
        {
            ServerLog.Write("LLM", msg);
        }

        /// <summary>
        /// Logs the approximate size of the outgoing request so context growth over a
        /// session can be measured (bytes and a rough char-based token estimate).
        /// </summary>
        private static void LogRequestSize(string provider, JObject body, string extra)
        {
            try
            {
                string s = body.ToString(Formatting.None);
                long toolsLen = 0;
                if (body["tools"] is JArray arr)
                    toolsLen = arr.ToString(Formatting.None).Length;
                Log("ctx " + provider + " bytes=" + s.Length + " tools_bytes=" + toolsLen +
                    " ~tokens=" + ((s.Length + 3) / 4) + " (" + extra + ")");
            }
            catch { }
        }

    }
}
