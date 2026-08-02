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
    public sealed class MCPServer
    {
        private static readonly Lazy<MCPServer> _instance = new Lazy<MCPServer>(() => new MCPServer());
        public static MCPServer Instance => _instance.Value;

        private HttpListener _listener;
        private Thread _serverThread;
        private volatile bool _running;
        private readonly ConcurrentDictionary<string, SseClient> _sseClients = new ConcurrentDictionary<string, SseClient>();
        private readonly ConcurrentQueue<JObject> _outgoingMessages = new ConcurrentQueue<JObject>();
        private string _serverUrl;

        private MCPServer() { }

        public bool IsRunning => _running;
        public int Port { get; private set; }
        public int ActiveConnections => _sseClients.Count;

        public void Initialize()
        {
            Port = MCPSettings.Port;
            _serverUrl = $"http://localhost:{Port}/";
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

            foreach (var kvp in _sseClients)
            {
                try { kvp.Value.Writer.Dispose(); } catch { }
            }
            _sseClients.Clear();

            Log("MCP Server stopped");
        }

        private void ListenLoop()
        {
            while (_running)
            {
                try
                {
                    IAsyncResult result = _listener.BeginGetContext(HandleRequest, null);
                    WaitHandle waitHandle = result.AsyncWaitHandle;
                    try
                    {
                        if (!waitHandle.WaitOne(1000))
                            continue;

                        if (_listener.IsListening)
                        {
                            HttpListenerContext ctx = _listener.EndGetContext(result);
                            ProcessRequest(ctx);
                        }
                    }
                    finally
                    {
                        waitHandle.Close();
                    }
                }
                catch (ObjectDisposedException) { break; }
                catch (HttpListenerException) { break; }
                catch (Exception ex)
                {
                    Log($"Listen error: {ex.Message}");
                }
            }
        }

        private void HandleRequest(IAsyncResult ar)
        {
            try
            {
                if (!_listener.IsListening) return;
                HttpListenerContext ctx = _listener.EndGetContext(ar);
                ProcessRequest(ctx);
            }
            catch { }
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

                if (path == "" && method == "GET")
                {
                    HandleSseConnection(ctx, legacy: false);
                }
                else if (path == "" && method == "POST")
                {
                    HandleMessage(ctx);
                }
                else if (path == "/sse" && method == "GET")
                {
                    HandleSseConnection(ctx, legacy: true);
                }
                else if ((path == "/sse" || path == "/messages") && method == "POST")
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

        private void HandleSseConnection(HttpListenerContext ctx, bool legacy)
        {
            string clientId = Guid.NewGuid().ToString("N");
            ctx.Response.ContentType = "text/event-stream";
            ctx.Response.Headers.Add("Cache-Control", "no-cache");
            ctx.Response.Headers.Add("Connection", "keep-alive");
            ctx.Response.StatusCode = 200;

            Stream outputStream = ctx.Response.OutputStream;
            var writer = new StreamWriter(outputStream, Encoding.UTF8);

            var client = new SseClient { Id = clientId, Writer = writer, Stream = outputStream };
            _sseClients.TryAdd(clientId, client);

            Log($"SSE client connected: {clientId}");

            if (legacy)
                SendSseEvent(writer, "endpoint", $"/messages?sessionId={clientId}");

            try
            {
                byte[] buffer = new byte[1024];
                while (_running && ctx.Response.OutputStream.CanWrite)
                {
                    Thread.Sleep(500);

                    if (_outgoingMessages.TryDequeue(out JObject msg))
                    {
                        string data = msg.ToString(Formatting.None);
                        SendSseEvent(writer, "message", data);
                    }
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

        private void SendSseEvent(StreamWriter writer, string eventType, string data)
        {
            try
            {
                writer.Write($"event: {eventType}\n");
                writer.Write($"data: {data}\n\n");
                writer.Flush();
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
                var argsDict = new Dictionary<string, object>();
                if (arguments is JObject obj)
                {
                    foreach (var prop in obj.Properties())
                    {
                        argsDict[prop.Name] = ConvertJTokenToObject(prop.Value);
                    }
                }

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

        private JObject HandlePromptsList(JToken id, JToken @params)
        {
            return CreateResultResponse(id, new JObject { ["prompts"] = new JArray() });
        }

        private JObject HandlePromptsGet(JToken id, JToken @params)
        {
            return CreateErrorResponse(id, -32601, "Prompts not implemented");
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

        private object ConvertJTokenToObject(JToken token)
        {
            switch (token.Type)
            {
                case JTokenType.Object:
                    var dict = new Dictionary<string, object>();
                    foreach (var prop in ((JObject)token).Properties())
                        dict[prop.Name] = ConvertJTokenToObject(prop.Value);
                    return dict;
                case JTokenType.Array:
                    var list = new List<object>();
                    foreach (var item in (JArray)token)
                        list.Add(ConvertJTokenToObject(item));
                    return list;
                case JTokenType.Integer: return token.Value<long>();
                case JTokenType.Float: return token.Value<double>();
                case JTokenType.Boolean: return token.Value<bool>();
                case JTokenType.Null: return null;
                default: return token.ToString();
            }
        }

        private void Log(string message)
        {
            ServerLog.Write("MCP", message);
        }

        private class SseClient
        {
            public string Id { get; set; }
            public StreamWriter Writer { get; set; }
            public Stream Stream { get; set; }
        }
    }
}
