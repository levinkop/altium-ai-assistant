using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AI.Assistant
{
    /// <summary>
    /// HTTP + SSE MCP server (JSON-RPC 2.0). Fully async: a single accept loop and
    /// one async SSE pump per client that blocks only on the outbox semaphore, so
    /// connections do not occupy thread-pool threads while idle. Altium.SDK work is
    /// still marshalled to Altium's main thread by the tool handlers themselves.
    /// </summary>
    public sealed class MCPServer : IDisposable
    {
        private HttpListener _listener;
        private Task _serverTask;
        private volatile bool _running;
        private readonly ConcurrentDictionary<string, SseClient> _sseClients = new ConcurrentDictionary<string, SseClient>();
        private string _serverUrl;
        private bool _shutdownHooked;

        public bool IsRunning => _running;
        public int Port { get; private set; }
        public int ActiveConnections => _sseClients.Count;

        public void Initialize()
        {
            Port = MCPSettings.Port;
            _serverUrl = $"http://localhost:{Port}/";

            // Clean shutdown on Altium exit: close the listener and wake the SSE pumps.
            if (!_shutdownHooked)
            {
                _shutdownHooked = true;
                AppDomain.CurrentDomain.ProcessExit += (s, e) =>
                {
                    try { Stop(); }
                    catch (Exception ex) { Catch.Log("ProcessExit", ex); }
                };
            }
        }

        public void Start()
        {
            if (_running) return;

            try
            {
                _listener = new HttpListener();
                _listener.Prefixes.Add(_serverUrl);
                _listener.Start();
                _running = true;

                _serverTask = Task.Run((Func<Task>)ListenLoopAsync);

                Log($"MCP Server started on {_serverUrl}");
            }
            catch (Exception ex)
            {
                Log("Failed to start MCP Server: " + ex.Message);
                _running = false;
            }
        }

        public void Stop()
        {
            if (!_running) return;
            _running = false;

            try { _listener?.Stop(); } catch (Exception ex) { Catch.Log("Stop.Listener", ex); }
            try { _listener?.Close(); } catch (Exception ex) { Catch.Log("Stop.Listener.Close", ex); }

            // Wake every SSE pump so it observes _running == false and exits promptly.
            // The writers are NOT disposed here: each SSE pump owns and disposes its own
            // writer once its loop ends, so there is no cross-thread writer race.
            foreach (var kvp in _sseClients)
            {
                try { kvp.Value.Signal.Release(); }
                catch (Exception ex) { Catch.Log("Stop.Signal", ex); }
            }

            _sseClients.Clear();
            Log("MCP Server stopped");
        }

        /// <summary>Enqueues a server-initiated message to a specific SSE client.</summary>
        public void SendToClient(string clientId, JObject message)
        {
            if (message == null || clientId == null) return;
            if (_sseClients.TryGetValue(clientId, out SseClient client))
            {
                client.Outgoing.Enqueue(message);
                try { client.Signal.Release(); }
                catch (Exception ex) { Catch.Log("SendToClient", ex); }
            }
        }

        /// <summary>Enqueues a message to all connected SSE clients.</summary>
        public void Broadcast(JObject message)
        {
            if (message == null) return;
            foreach (var kvp in _sseClients)
            {
                kvp.Value.Outgoing.Enqueue(message);
                try { kvp.Value.Signal.Release(); }
                catch (Exception ex) { Catch.Log("Broadcast", ex); }
            }
        }

        /// <summary>
        /// Accept loop. Each request is dispatched as a task so a long-lived SSE
        /// connection never blocks the listener. When the listener is stopped, the
        /// pending GetContextAsync throws and the loop exits.
        /// </summary>
        private async Task ListenLoopAsync()
        {
            while (_running)
            {
                HttpListenerContext ctx;
                try
                {
                    ctx = await _listener.GetContextAsync();
                }
                catch (ObjectDisposedException) { break; }
                catch (HttpListenerException ex)
                {
                    if (!_running) break;
                    Catch.Log("ListenLoop", ex);
                    continue;
                }
                catch (Exception ex)
                {
                    if (!_running) break;
                    Catch.Log("ListenLoop", ex);
                    continue;
                }
                if (ctx == null) continue;

                Task t = ProcessRequestAsync(ctx);
                _ = t.ContinueWith(prev =>
                {
                    if (prev.IsFaulted) Log("Request task faulted: " + prev.Exception);
                }, TaskContinuationOptions.OnlyOnFaulted);
            }
        }

        private async Task ProcessRequestAsync(HttpListenerContext ctx)
        {
            try
            {
                string path = ctx.Request.Url.AbsolutePath.TrimEnd('/');
                string method = ctx.Request.HttpMethod;

                ctx.Response.AppendHeader("Access-Control-Allow-Origin", "*");
                ctx.Response.AppendHeader("Access-Control-Allow-Methods", "GET, POST, OPTIONS");
                ctx.Response.AppendHeader("Access-Control-Allow-Headers", "Content-Type, Authorization");

                if (method == "OPTIONS")
                {
                    ctx.Response.StatusCode = 200;
                    ctx.Response.Close();
                    return;
                }

                if (path != "/health" && !await CheckAuthAsync(ctx))
                    return;

                if (path == "" && method == "GET")
                {
                    await HandleSseConnectionAsync(ctx, legacy: true);
                }
                else if (path == "" && method == "POST")
                {
                    await HandleMessageAsync(ctx);
                }
                else if ((path == "/sse" || path == "/mcp") && method == "GET")
                {
                    await HandleSseConnectionAsync(ctx, legacy: false);
                }
                else if ((path == "/sse" || path == "/messages" || path == "/mcp") && method == "POST")
                {
                    await HandleMessageAsync(ctx);
                }
                else if (path == "/health" && method == "GET")
                {
                    await WriteJsonResponseAsync(ctx, new { status = "ok", connections = _sseClients.Count, running = _running });
                }
                else
                {
                    ctx.Response.StatusCode = 404;
                    await WriteJsonResponseAsync(ctx, new { error = "Not found" });
                }
            }
            catch (Exception ex)
            {
                Catch.Log("ProcessRequest", ex);
                try
                {
                    ctx.Response.StatusCode = 500;
                    await WriteJsonResponseAsync(ctx, new { error = ex.Message });
                }
                catch (Exception writeEx)
                {
                    Catch.Log("ProcessRequest.Write", writeEx);
                }
            }
        }

        /// <summary>
        /// Optional bearer-token check. When MCPAuthToken is configured, requests must
        /// carry "Authorization: Bearer &lt;token&gt;" or "X-Mcp-Token: &lt;token&gt;".
        /// </summary>
        private async Task<bool> CheckAuthAsync(HttpListenerContext ctx)
        {
            string token = MCPSettings.AuthToken;
            if (string.IsNullOrEmpty(token)) return true;

            string provided = ctx.Request.Headers["X-Mcp-Token"];
            if (string.IsNullOrEmpty(provided))
            {
                string auth = ctx.Request.Headers["Authorization"];
                if (!string.IsNullOrEmpty(auth) && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                    provided = auth.Substring(7).Trim();
            }
            if (string.Equals(provided, token, StringComparison.Ordinal))
                return true;

            Log("Rejected request (bad/missing auth token): " + ctx.Request.Url.AbsolutePath);
            ctx.Response.StatusCode = 401;
            await WriteJsonResponseAsync(ctx, new { error = "Unauthorized: provide the MCP auth token via 'Authorization: Bearer <token>' or 'X-Mcp-Token'." });
            return false;
        }

        private async Task HandleSseConnectionAsync(HttpListenerContext ctx, bool legacy)
        {
            string clientId = Guid.NewGuid().ToString("N");
            ctx.Response.ContentType = "text/event-stream";
            ctx.Response.Headers.Add("Cache-Control", "no-cache");
            ctx.Response.Headers.Add("Connection", "keep-alive");
            ctx.Response.StatusCode = 200;

            var client = new SseClient
            {
                Id = clientId,
                Writer = new StreamWriter(ctx.Response.OutputStream, Encoding.UTF8) { AutoFlush = false },
                Outgoing = new ConcurrentQueue<JObject>(),
                Signal = new SemaphoreSlim(0, int.MaxValue)
            };
            _sseClients.TryAdd(clientId, client);

            Log($"SSE client connected: {clientId}");

            try
            {
                // Announce the message endpoint immediately so the client sees the
                // handshake and the HTTP response headers are flushed to the wire.
                await SendSseEventAsync(client.Writer, "endpoint", $"/messages?sessionId={clientId}");
                if (legacy)
                    await SendSseEventAsync(client.Writer, "hello", "connected");
                await client.Writer.FlushAsync();

                while (_running)
                {
                    // Block on the outbox without holding a thread; timeout drives keep-alive.
                    bool signaled;
                    try { signaled = await client.Signal.WaitAsync(TimeSpan.FromSeconds(15)); }
                    catch (ObjectDisposedException) { break; }

                    if (!signaled)
                    {
                        await client.Writer.WriteAsync(": keep-alive\n\n");
                        await client.Writer.FlushAsync();
                        continue;
                    }

                    bool wrote = false;
                    JObject msg;
                    while (client.Outgoing.TryDequeue(out msg))
                    {
                        await SendSseEventAsync(client.Writer, "message", msg.ToString(Formatting.None));
                        wrote = true;
                    }
                    if (wrote)
                        await client.Writer.FlushAsync();
                }
            }
            catch (Exception ex)
            {
                Catch.Log("SseLoop", ex);
            }
            finally
            {
                _sseClients.TryRemove(clientId, out _);
                try { client.Signal.Dispose(); } catch (Exception ex) { Catch.Log("SseLoop.Signal", ex); }
                try { client.Writer.Dispose(); } catch (Exception ex) { Catch.Log("SseLoop.Writer", ex); }
                Log($"SSE client disconnected: {clientId}");
            }
        }

        private static async Task SendSseEventAsync(StreamWriter writer, string eventType, string data)
        {
            await writer.WriteAsync($"event: {eventType}\ndata: {data}\n\n");
        }

        private async Task HandleMessageAsync(HttpListenerContext ctx)
        {
            string body;
            using (var reader = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding))
            {
                body = await reader.ReadToEndAsync();
            }

            JObject request;
            try
            {
                request = JObject.Parse(body);
            }
            catch (Exception ex)
            {
                Catch.Log("HandleMessage.Parse", ex);
                await WriteJsonResponseAsync(ctx, CreateErrorResponse(null, -32700, "Parse error"));
                return;
            }

            JObject response = ProcessJsonRpc(request);

            if (response != null && request["id"] != null)
            {
                if (response["id"] == null)
                    response["id"] = request["id"];
                await WriteJsonResponseAsync(ctx, response);
            }
            else
            {
                ctx.Response.StatusCode = 202;
                ctx.Response.Close();
            }
        }

        private JObject ProcessJsonRpc(JObject request)
        {
            string method = request["method"]?.ToString();
            JToken id = request["id"];
            JToken @params = request["params"];

            if (request["jsonrpc"]?.ToString() != "2.0")
                return CreateErrorResponse(id, -32600, "Invalid Request: jsonrpc must be 2.0");

            switch (method)
            {
                case "initialize":
                    return HandleInitialize(id, @params);
                case "notifications/initialized":
                    return null;
                case "tools/list":
                    return HandleToolsList(id, @params);
                case "tools/call":
                    return HandleToolCall(id, @params);
                case "resources/list":
                    return HandleResourcesList(id, @params);
                case "resources/read":
                    return HandleResourcesRead(id, @params);
                case "prompts/list":
                    return HandlePromptsList(id, @params);
                case "prompts/get":
                    return HandlePromptsGet(id, @params);
                case "ping":
                    return CreateResultResponse(id, new { });
                default:
                    return CreateErrorResponse(id, -32601, $"Method not found: {method}");
            }
        }

        private JObject HandleInitialize(JToken id, JToken @params)
        {
            var result = new JObject
            {
                ["protocolVersion"] = MCPSettings.ProtocolVersion,
                ["capabilities"] = new JObject
                {
                    ["tools"] = new JObject { ["listChanged"] = false },
                    ["resources"] = new JObject { ["listChanged"] = false, ["subscribe"] = false },
                    ["prompts"] = new JObject { ["listChanged"] = false }
                },
                ["serverInfo"] = new JObject
                {
                    ["name"] = MCPSettings.MCPServerName,
                    ["version"] = MCPSettings.MCPVersion
                }
            };
            return CreateResultResponse(id, result);
        }

        private JObject HandleToolsList(JToken id, JToken @params)
        {
            var tools = MCPToolRegistry.GetAllTools();
            var toolArray = new JArray();
            foreach (var tool in tools)
            {
                toolArray.Add(tool.ToJson());
            }
            return CreateResultResponse(id, new JObject { ["tools"] = toolArray });
        }

        private JObject HandleToolCall(JToken id, JToken @params)
        {
            string toolName = @params?["name"]?.ToString();
            JToken arguments = @params?["arguments"];

            if (string.IsNullOrEmpty(toolName))
                return CreateErrorResponse(id, -32602, "Tool name is required");

            MCPTool tool = MCPToolRegistry.GetTool(toolName);
            if (tool == null)
                return CreateErrorResponse(id, -32602, $"Unknown tool: {toolName}");

            try
            {
                Dictionary<string, object> argsDict = JsonUtil.ToDictionary(arguments);

                ToolResult result = tool.Handler(argsDict);
                var content = new JArray
                {
                    new JObject { ["type"] = "text", ["text"] = result.ToString() }
                };
                if (result.IsError)
                    return CreateResultResponse(id, new JObject { ["content"] = content, ["isError"] = true });
                return CreateResultResponse(id, new JObject { ["content"] = content });
            }
            catch (Exception ex)
            {
                Catch.Log("HandleToolCall." + toolName, ex);
                return CreateResultResponse(id, new JObject
                {
                    ["content"] = new JArray
                    {
                        new JObject { ["type"] = "text", ["text"] = "Error: " + ex.Message }
                    },
                    ["isError"] = true
                });
            }
        }

        private JObject HandleResourcesList(JToken id, JToken @params)
        {
            var resources = new JArray();
            if (AgentContext.FindPath() != null)
            {
                resources.Add(new JObject
                {
                    ["uri"] = AgentContext.ResourceUri,
                    ["name"] = AgentContext.ResourceName,
                    ["mimeType"] = AgentContext.ResourceMime
                });
            }
            return CreateResultResponse(id, new JObject { ["resources"] = resources });
        }

        private JObject HandleResourcesRead(JToken id, JToken @params)
        {
            string uri = @params?["uri"]?.ToString();
            if (!string.IsNullOrEmpty(uri) && uri.Equals(AgentContext.ResourceUri, StringComparison.OrdinalIgnoreCase))
            {
                string content = AgentContext.Load() ?? "";
                return CreateResultResponse(id, new JObject
                {
                    ["contents"] = new JArray
                    {
                        new JObject
                        {
                            ["uri"] = AgentContext.ResourceUri,
                            ["mimeType"] = AgentContext.ResourceMime,
                            ["text"] = content
                        }
                    }
                });
            }
            return CreateErrorResponse(id, -32602, "Unknown resource: " + uri);
        }

        private static readonly Dictionary<string, string> PromptTemplates = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["review-schematic"] = "Review the schematics of the current project: list all sheets and components, check for missing footprints, undriven inputs and single-pin nets. Compile the project and summarize violations by severity with a fix suggestion for each.",
            ["review-pcb"] = "Review the current PCB: stackup, design rules, unrouted nets (ratsnest), DRC violations. Produce a prioritized issue list (critical first) with exact objects and coordinates.",
            ["check-bom"] = "Extract and validate the BOM: group by value+footprint, flag missing footprints/values/MPNs, duplicate designators. Suggest corrections and prepare the export.",
            ["prepare-for-fab"] = "Prepare the board for fabrication: run DRC, check unrouted nets, verify board outline and stackup, verify silkscreen overlaps where possible, then list the outputs to generate (Gerber, drill, pick&place, BOM).",
            ["design-from-datasheet"] = "Design a schematic from a component datasheet: fetch the PDF, extract the pin table, create a SchLib symbol, generate a matching footprint, place the part on a sheet and wire its decoupling/power per the datasheet's typical application circuit."
        };

        private JObject HandlePromptsList(JToken id, JToken @params)
        {
            var arr = new JArray();
            foreach (var kvp in PromptTemplates)
            {
                arr.Add(new JObject
                {
                    ["name"] = kvp.Key,
                    ["description"] = kvp.Value.Length > 120 ? kvp.Value.Substring(0, 120) + "..." : kvp.Value
                });
            }
            return CreateResultResponse(id, new JObject { ["prompts"] = arr });
        }

        private JObject HandlePromptsGet(JToken id, JToken @params)
        {
            string name = @params?["name"]?.ToString();
            if (string.IsNullOrEmpty(name) || !PromptTemplates.TryGetValue(name, out string template))
                return CreateErrorResponse(id, -32602, "Unknown prompt: " + name);
            return CreateResultResponse(id, new JObject
            {
                ["description"] = template,
                ["messages"] = new JArray
                {
                    new JObject
                    {
                        ["role"] = "user",
                        ["content"] = new JObject { ["type"] = "text", ["text"] = template }
                    }
                }
            });
        }

        private JObject CreateResultResponse(JToken id, object result)
        {
            return new JObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["result"] = result is JToken ? (JToken)result : JToken.FromObject(result)
            };
        }

        private JObject CreateErrorResponse(JToken id, int code, string message)
        {
            return new JObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["error"] = new JObject
                {
                    ["code"] = code,
                    ["message"] = message
                }
            };
        }

        private async Task WriteJsonResponseAsync(HttpListenerContext ctx, object data)
        {
            string json = JsonConvert.SerializeObject(data, Formatting.None);
            byte[] buffer = Encoding.UTF8.GetBytes(json);
            ctx.Response.ContentType = "application/json";
            ctx.Response.ContentEncoding = Encoding.UTF8;
            ctx.Response.ContentLength64 = buffer.Length;
            await ctx.Response.OutputStream.WriteAsync(buffer, 0, buffer.Length);
            ctx.Response.Close();
        }

        public void Dispose()
        {
            Stop();
        }

        private void Log(string message)
        {
            ServerLog.Write("MCP", message);
        }

        private sealed class SseClient
        {
            public string Id { get; set; }
            public StreamWriter Writer { get; set; }
            public ConcurrentQueue<JObject> Outgoing { get; set; }
            public SemaphoreSlim Signal { get; set; }
        }
    }
}
