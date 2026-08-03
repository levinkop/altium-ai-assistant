using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AI.Assistant
{
    public sealed class MCPServer
    {
        private static readonly Lazy<MCPServer> _instance = new Lazy<MCPServer>(() => new MCPServer());
        public static MCPServer Instance => _instance.Value;

        private HttpListener _listener;
        private Thread _serverThread;
        private volatile bool _running;
        private readonly ConcurrentDictionary<string, SseClient> _sseClients = new ConcurrentDictionary<string, SseClient>();
        private string _serverUrl;
        private bool _shutdownHooked;

        private MCPServer() { }

        public bool IsRunning => _running;
        public int Port { get; private set; }
        public int ActiveConnections => _sseClients.Count;

        public void Initialize()
        {
            Port = MCPSettings.Port;
            _serverUrl = $"http://localhost:{Port}/";

            // Clean shutdown on Altium exit: close the listener and all SSE streams.
            if (!_shutdownHooked)
            {
                _shutdownHooked = true;
                AppDomain.CurrentDomain.ProcessExit += (s, e) => Stop();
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

                _serverThread = new Thread(ListenLoop)
                {
                    IsBackground = true,
                    Name = "MCP-Server"
                };
                _serverThread.Start();

                Log($"MCP Server started on {_serverUrl}");
            }
            catch (Exception ex)
            {
                Log($"Failed to start MCP Server: {ex.Message}");
                _running = false;
            }
        }

        public void Stop()
        {
            if (!_running) return;
            _running = false;

            try { _listener?.Stop(); } catch { }
            try { _listener?.Close(); } catch { }

            // Do NOT dispose the SSE writers here: each SSE thread owns its writer and
            // disposes it in its own finally block once the loop sees _running == false.
            // Disposing from this thread would race with in-flight writes on that stream.
            _sseClients.Clear();

            Log("MCP Server stopped");
        }

        /// <summary>
        /// Enqueues a server-initiated message to a specific SSE client.
        /// </summary>
        public void SendToClient(string clientId, JObject message)
        {
            if (message == null || clientId == null) return;
            if (_sseClients.TryGetValue(clientId, out SseClient client))
                client.Outgoing.Enqueue(message);
        }

        /// <summary>Enqueues a message to all connected SSE clients.</summary>
        public void Broadcast(JObject message)
        {
            if (message == null) return;
            foreach (var kvp in _sseClients)
                kvp.Value.Outgoing.Enqueue(message);
        }

        /// <summary>
        /// Accept loop. Each request is handed to the thread pool so a long-lived SSE
        /// connection never blocks the listener. When the listener is stopped, the
        /// pending GetContext throws and the loop exits.
        /// </summary>
        private void ListenLoop()
        {
            while (_running)
            {
                HttpListenerContext ctx;
                try
                {
                    ctx = _listener.GetContext();
                }
                catch (ObjectDisposedException) { break; }
                catch (HttpListenerException) { break; }
                catch (Exception ex)
                {
                    Log($"Listen error: {ex.Message}");
                    continue;
                }
                if (ctx == null) continue;

                ThreadPool.QueueUserWorkItem(_ => ProcessRequest(ctx));
            }
        }

        private void ProcessRequest(HttpListenerContext ctx)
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

                if (path != "/health" && !CheckAuth(ctx))
                    return;

                if (path == "" && method == "GET")
                {
                    HandleSseConnection(ctx, legacy: true);
                }
                else if (path == "" && method == "POST")
                {
                    HandleMessage(ctx);
                }
                else if (path == "/sse" && method == "GET")
                {
                    HandleSseConnection(ctx, legacy: false);
                }
                else if (path == "/mcp" && method == "GET")
                {
                    HandleSseConnection(ctx, legacy: false);
                }
                else if ((path == "/sse" || path == "/messages" || path == "/mcp") && method == "POST")
                {
                    HandleMessage(ctx);
                }
                else if (path == "/health" && method == "GET")
                {
                    WriteJsonResponse(ctx, new { status = "ok", connections = _sseClients.Count, running = _running });
                }
                else
                {
                    ctx.Response.StatusCode = 404;
                    WriteJsonResponse(ctx, new { error = "Not found" });
                }
            }
            catch (Exception ex)
            {
                Log($"Request error: {ex.Message}");
                try
                {
                    ctx.Response.StatusCode = 500;
                    WriteJsonResponse(ctx, new { error = ex.Message });
                }
                catch { }
            }
        }

        /// <summary>
        /// Optional bearer-token check. When MCPAuthToken is configured, requests must
        /// carry "Authorization: Bearer &lt;token&gt;" or "X-Mcp-Token: &lt;token&gt;".
        /// </summary>
        private bool CheckAuth(HttpListenerContext ctx)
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
            WriteJsonResponse(ctx, new { error = "Unauthorized: provide the MCP auth token via 'Authorization: Bearer <token>' or 'X-Mcp-Token'." });
            return false;
        }

        private void HandleSseConnection(HttpListenerContext ctx, bool legacy)
        {
            string clientId = Guid.NewGuid().ToString("N");
            ctx.Response.ContentType = "text/event-stream";
            ctx.Response.Headers.Add("Cache-Control", "no-cache");
            ctx.Response.Headers.Add("Connection", "keep-alive");
            ctx.Response.StatusCode = 200;

            Stream outputStream = ctx.Response.OutputStream;
            var writer = new StreamWriter(outputStream, Encoding.UTF8) { AutoFlush = false };

            var client = new SseClient { Id = clientId, Writer = writer, Outgoing = new ConcurrentQueue<JObject>() };
            _sseClients.TryAdd(clientId, client);

            Log($"SSE client connected: {clientId}");

            try
            {
                // Announce the message endpoint immediately so the client sees the
                // handshake and the HTTP response headers are flushed to the wire.
                SendSseEvent(writer, "endpoint", $"/messages?sessionId={clientId}");
                if (legacy)
                    SendSseEvent(writer, "hello", "connected");
                writer.Flush();

                DateTime lastKeepAlive = DateTime.UtcNow;
                while (_running)
                {
                    bool wrote = false;
                    while (client.Outgoing.TryDequeue(out JObject msg))
                    {
                        SendSseEvent(writer, "message", msg.ToString(Formatting.None));
                        wrote = true;
                    }
                    if (wrote)
                    {
                        writer.Flush();
                        lastKeepAlive = DateTime.UtcNow;
                    }
                    else if ((DateTime.UtcNow - lastKeepAlive).TotalSeconds >= 15)
                    {
                        writer.Write(": keep-alive\n\n");
                        writer.Flush();
                        lastKeepAlive = DateTime.UtcNow;
                    }
                    Thread.Sleep(200);
                }
            }
            catch { }
            finally
            {
                _sseClients.TryRemove(clientId, out _);
                try { writer.Dispose(); } catch { }
                Log($"SSE client disconnected: {clientId}");
            }
        }

        private static void SendSseEvent(StreamWriter writer, string eventType, string data)
        {
            try
            {
                writer.Write($"event: {eventType}\n");
                writer.Write($"data: {data}\n\n");
            }
            catch { }
        }

        private void HandleMessage(HttpListenerContext ctx)
        {
            string body;
            using (var reader = new StreamReader(ctx.Request.InputStream, ctx.Request.ContentEncoding))
            {
                body = reader.ReadToEnd();
            }

            JObject request;
            try
            {
                request = JObject.Parse(body);
            }
            catch
            {
                WriteJsonResponse(ctx, CreateErrorResponse(null, -32700, "Parse error"));
                return;
            }

            JObject response = ProcessJsonRpc(request);

            if (response != null && request["id"] != null && response["id"] != null)
            {
                WriteJsonResponse(ctx, response);
            }
            else if (response != null && request["id"] != null)
            {
                response["id"] = request["id"];
                WriteJsonResponse(ctx, response);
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

                string result = tool.Handler(argsDict);
                return CreateResultResponse(id, new JObject
                {
                    ["content"] = new JArray
                    {
                        new JObject
                        {
                            ["type"] = "text",
                            ["text"] = result
                        }
                    }
                });
            }
            catch (Exception ex)
            {
                return CreateResultResponse(id, new JObject
                {
                    ["content"] = new JArray
                    {
                        new JObject
                        {
                            ["type"] = "text",
                            ["text"] = $"Error: {ex.Message}"
                        }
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

        private void WriteJsonResponse(HttpListenerContext ctx, object data)
        {
            string json = JsonConvert.SerializeObject(data, Formatting.None);
            byte[] buffer = Encoding.UTF8.GetBytes(json);
            ctx.Response.ContentType = "application/json";
            ctx.Response.ContentEncoding = Encoding.UTF8;
            ctx.Response.ContentLength64 = buffer.Length;
            ctx.Response.OutputStream.Write(buffer, 0, buffer.Length);
            ctx.Response.Close();
        }

        private void Log(string message)
        {
            ServerLog.Write("MCP", message);
        }

        private class SseClient
        {
            public string Id { get; set; }
            public StreamWriter Writer { get; set; }
            public ConcurrentQueue<JObject> Outgoing { get; set; }
        }
    }
}
