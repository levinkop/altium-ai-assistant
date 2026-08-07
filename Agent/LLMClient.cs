using System;
using System.Collections.Generic;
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

        public JObject ToJson()
        {
            var obj = new JObject { ["role"] = Role, ["content"] = Content ?? "" };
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

        public async Task<LLMChatResult> ChatAsync(List<ChatMessage> messages, List<MCPTool> tools, CancellationToken ct)
        {
            var profile = AgentManager.Instance.Active;
            if (profile == null)
                return new LLMChatResult { Error = "No active agent provider configured" };

            return string.Equals(profile.Type, "anthropic", StringComparison.OrdinalIgnoreCase)
                ? await ChatAnthropicAsync(profile, messages, tools, ct)
                : await ChatOpenAIAsync(profile, messages, tools, ct);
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

                HttpResult call = await PostWithRetryAsync(url, body, req =>
                {
                    if (!string.IsNullOrEmpty(profile.Key))
                        req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + profile.Key);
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
                var choice = json["choices"]?[0];
                if (choice == null)
                    return new LLMChatResult { Error = "No choices in LLM response" };

                var message = choice["message"];
                if (message == null)
                    return new LLMChatResult { Error = "No message in LLM response" };

                string content = message["content"]?.Value<string>() ?? "";
                if (string.IsNullOrWhiteSpace(content))
                {
                    string reasoning = message["reasoning_content"]?.Value<string>() ?? "";
                    if (!string.IsNullOrWhiteSpace(reasoning))
                        content = reasoning;
                }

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

                return new LLMChatResult { Message = result };
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Log("error " + ex.Message);
                return new LLMChatResult { Error = ex.Message };
            }
        }

        private async Task<LLMChatResult> ChatAnthropicAsync(AgentProfile profile, List<ChatMessage> messages, List<MCPTool> tools, CancellationToken ct)
        {
            try
            {
                string url = profile.Base.TrimEnd('/') + "/v1/messages";

                string system = null;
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
                        msgs.Add(new JObject
                        {
                            ["role"] = "user",
                            ["content"] = new JArray
                            {
                                new JObject
                                {
                                    ["type"] = "tool_result",
                                    ["tool_use_id"] = m.ToolCallId,
                                    ["content"] = m.Content ?? ""
                                }
                            }
                        });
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
                    msgs.Add(new JObject { ["role"] = "user", ["content"] = m.Content ?? "" });
                }

                var body = new JObject
                {
                    ["model"] = profile.Model,
                    ["max_tokens"] = 4096,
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
                return new LLMChatResult { Message = result };
            }
            catch (OperationCanceledException)
            {
                throw;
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
                    HttpResponseMessage resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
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
                HttpResponseMessage resp = await _http.GetAsync(url).ConfigureAwait(false);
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
            catch { }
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
                catch { }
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
