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
    ///
    /// Transport: legacy GET /sse handshake + POST /messages JSON-RPC (SSE
    /// notifications), plus the modern Streamable HTTP transport on POST /mcp
    /// (session header + response over the same SSE stream). Also implements
    /// progress/logging notifications, resource templates, completion and roots.
    /// </summary>
    public sealed class MCPServer : IDisposable
    {
        private HttpListener _listener;
        private Task _serverTask;
        private volatile bool _running;
        private readonly ConcurrentDictionary<string, SseClient> _sseClients = new ConcurrentDictionary<string, SseClient>();
        private readonly SemaphoreSlim _requestGate;
        private readonly ConcurrentDictionary<string, CancellationTokenSource> _inflight = new ConcurrentDictionary<string, CancellationTokenSource>();
        private string _serverUrl;
        private bool _shutdownHooked;
        private bool _logHooked;

        public bool IsRunning => _running;
        public int Port { get; private set; }
        public int ActiveConnections => _sseClients.Count;

        public MCPServer()
        {
            _requestGate = new SemaphoreSlim(MCPSettings.MaxConcurrentRequests, MCPSettings.MaxConcurrentRequests);
        }

        public void Initialize()
        {
            Port = MCPSettings.Port;
            _serverUrl = $"http://{MCPSettings.BindHost}:{Port}/";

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

            // Forward plugin log lines to MCP clients that enable the logging capability.
            // Subscribed here (not in Initialize) so a stop/start cycle re-arms it; the
            // flag prevents a double subscription on repeated Start calls.
            if (!_logHooked)
            {
                _logHooked = true;
                ServerLog.Message += OnServerLog;
            }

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

        // ------------------------------------------------ subscriptions/listen (2026-07-28)

        /// <summary>Notifies subscription/listen clients that the tool list changed.</summary>
        public void NotifyToolsChanged() => PublishListChanged("toolsListChanged", "notifications/tools/list_changed");

        /// <summary>Notifies subscription/listen clients that the prompt list changed.</summary>
        public void NotifyPromptsChanged() => PublishListChanged("promptsListChanged", "notifications/prompts/list_changed");

        /// <summary>Notifies subscription/listen clients that the resource list changed.</summary>
        public void NotifyResourcesChanged() => PublishListChanged("resourcesListChanged", "notifications/resources/list_changed");

        private void PublishListChanged(string filterKey, string method)
        {
            foreach (var kvp in _sseClients)
            {
                SseClient client = kvp.Value;
                JObject filter = client.SubscriptionFilter;
                if (filter == null || !IsTrue(filter[filterKey])) continue;

                var note = new JObject
                {
                    ["jsonrpc"] = "2.0",
                    ["method"] = method,
                    ["params"] = new JObject(),
                    ["_meta"] = new JObject { [McpProtocol.MetaSubscriptionId] = client.SubscriptionId }
                };
                client.Outgoing.Enqueue(note);
                try { client.Signal.Release(); }
                catch (Exception ex) { Catch.Log("PublishListChanged", ex); }
            }
        }

        /// <summary>Notifies subscription/listen clients that a specific resource changed
        /// (only clients that subscribed to that URI).</summary>
        public void NotifyResourceUpdated(string uri)
        {
            if (string.IsNullOrEmpty(uri)) return;
            foreach (var kvp in _sseClients)
            {
                SseClient client = kvp.Value;
                JArray subs = client.SubscriptionFilter?["resourceSubscriptions"] as JArray;
                if (subs == null) continue;
                bool match = false;
                foreach (JToken t in subs)
                    if (string.Equals(t.ToString(), uri, StringComparison.Ordinal)) { match = true; break; }
                if (!match) continue;

                var note = new JObject
                {
                    ["jsonrpc"] = "2.0",
                    ["method"] = "notifications/resources/updated",
                    ["params"] = new JObject { ["uri"] = uri },
                    ["_meta"] = new JObject { [McpProtocol.MetaSubscriptionId] = client.SubscriptionId }
                };
                client.Outgoing.Enqueue(note);
                try { client.Signal.Release(); }
                catch (Exception ex) { Catch.Log("NotifyResourceUpdated", ex); }
            }
        }

        private static bool IsTrue(JToken token)
        {
            return token != null && token.Type == JTokenType.Boolean && token.Value<bool>();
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

                // ---- CORS / CSRF protection -------------------------------------------
                // A malicious website could otherwise POST to localhost:9100 and drive
                // this Altium instance. Without an auth token we only allow browser
                // origins that are loopback. With a token set, cross-origin is fine
                // (the caller proves identity on every request).
                string origin = ctx.Request.Headers["Origin"];
                bool originOk = true;
                if (!string.IsNullOrEmpty(origin))
                {
                    originOk = string.IsNullOrEmpty(MCPSettings.AuthToken) ? IsLoopbackOrigin(origin) : true;
                }
                if (!originOk)
                {
                    Log("Rejected cross-origin request from: " + origin + " " + ctx.Request.Url.AbsolutePath);
                    ctx.Response.StatusCode = 403;
                    await WriteJsonResponseAsync(ctx, new { error = "Cross-origin request rejected (set MCPAuthToken to allow remote origins)." });
                    return;
                }
                ApplyCorsHeaders(ctx);

                if (method == "OPTIONS")
                {
                    ctx.Response.StatusCode = 200;
                    ctx.Response.Close();
                    return;
                }

                if (path != "/health" && !await CheckAuthAsync(ctx))
                    return;

                if (method == "GET")
                {
                    if (path == "" || path == "/sse" || path == "/mcp")
                        await HandleSseConnectionAsync(ctx, legacy: path != "/mcp");
                    else if (path == "/health")
                        await WriteJsonResponseAsync(ctx, new { status = "ok", connections = _sseClients.Count, running = _running });
                    else
                        await NotFoundAsync(ctx);
                }
                else if (method == "POST")
                {
                    if (path == "" || path == "/sse" || path == "/messages" || path == "/mcp")
                    {
                        // Streamable HTTP: when the client asks for SSE on the response,
                        // the response (and any notifications) flow over one stream with a
                        // session id. Otherwise it is a one-shot JSON-RPC exchange.
                        bool wantsStream = AcceptsEventStream(ctx);
                        await HandleMessageAsync(ctx, wantsStream);
                    }
                    else
                        await NotFoundAsync(ctx);
                }
                else
                {
                    await NotFoundAsync(ctx);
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

        private static bool IsLoopbackOrigin(string origin)
        {
            try
            {
                var u = new Uri(origin);
                if (u.IsLoopback) return true;
                string host = u.Host;
                return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
                    || host == "127.0.0.1" || host == "[::1]" || host == "::1";
            }
            catch (Exception ex)
            {
                Catch.Log("IsLoopbackOrigin", ex);
                return false;
            }
        }

        private void ApplyCorsHeaders(HttpListenerContext ctx)
        {
            string origin = ctx.Request.Headers["Origin"];
            ctx.Response.AppendHeader("Access-Control-Allow-Origin", string.IsNullOrEmpty(origin) ? "*" : origin);
            ctx.Response.AppendHeader("Access-Control-Allow-Methods", "GET, POST, OPTIONS");
            ctx.Response.AppendHeader("Access-Control-Allow-Headers", "Content-Type, Authorization, X-Mcp-Token, Mcp-Session-Id");
            ctx.Response.AppendHeader("Vary", "Origin");
        }

        private static bool AcceptsEventStream(HttpListenerContext ctx)
        {
            string accept = ctx.Request.Headers["Accept"];
            return !string.IsNullOrEmpty(accept)
                && accept.IndexOf("text/event-stream", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private async Task NotFoundAsync(HttpListenerContext ctx)
        {
            ctx.Response.StatusCode = 404;
            await WriteJsonResponseAsync(ctx, new { error = "Not found" });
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

        // ------------------------------------------------------------------ SSE transport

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
                Signal = new SemaphoreSlim(0, int.MaxValue),
                LogLevel = MCPSettings.MCPLogLevel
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

                await RunSsePumpAsync(client);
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

        /// <summary>
        /// Shared outbox pump for legacy SSE connections and streamable HTTP sessions.
        /// Blocks on the outbox semaphore without holding a thread; keep-alives are
        /// emitted when no message arrives for 15 s. Exits when the server stops or the
        /// connection breaks.
        /// </summary>
        private async Task RunSsePumpAsync(SseClient client)
        {
            while (_running)
            {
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

        private static async Task SendSseEventAsync(StreamWriter writer, string eventType, string data)
        {
            await writer.WriteAsync($"event: {eventType}\ndata: {data}\n\n");
        }

        // ------------------------------------------------------------------ JSON-RPC message handling

        private async Task HandleMessageAsync(HttpListenerContext ctx, bool wantsStream)
        {
            string body;
            try
            {
                body = await ReadBodyAsync(ctx);
            }
            catch (BodyTooLargeException)
            {
                ctx.Response.StatusCode = 413;
                await WriteJsonResponseAsync(ctx, new { error = "Request body too large." });
                return;
            }
            catch (Exception ex)
            {
                Catch.Log("HandleMessage.Read", ex);
                ctx.Response.StatusCode = 400;
                await WriteJsonResponseAsync(ctx, new { error = "Bad request: " + ex.Message });
                return;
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

            // 2026-07-28 standard headers (Mcp-Method / Mcp-Name / MCP-Protocol-Version)
            // are validated when present: a mismatch is a HeaderMismatchError (HTTP 400).
            string headerError = ValidateRequestHeaders(ctx, request);
            if (headerError != null)
            {
                Log("Header mismatch: " + headerError);
                ctx.Response.StatusCode = 400;
                await WriteJsonResponseAsync(ctx, CreateHeaderMismatchResponse(request["id"], headerError));
                return;
            }

            // Bound concurrent request processing (the gate is only for message handling,
            // long-lived SSE connections do not occupy it).
            if (!await _requestGate.WaitAsync(TimeSpan.FromSeconds(30)))
            {
                ctx.Response.StatusCode = 503;
                await WriteJsonResponseAsync(ctx, new { error = "Server busy." });
                return;
            }
            try
            {
                if (wantsStream)
                {
                    await HandleStreamableRequestAsync(ctx, request);
                }
                else
                {
                    await HandleOneShotRequestAsync(ctx, request);
                }
            }
            finally
            {
                try { _requestGate.Release(); } catch (Exception ex) { Catch.Log("HandleMessage.Gate", ex); }
            }
        }

        /// <summary>Streamable HTTP: the JSON-RPC response is written over an SSE stream
        /// that also carries progress/logging notifications; a session id is assigned.</summary>
        private async Task HandleStreamableRequestAsync(HttpListenerContext ctx, JObject request)
        {
            string clientId = Guid.NewGuid().ToString("N");
            ctx.Response.ContentType = "text/event-stream";
            ctx.Response.Headers.Add("Cache-Control", "no-cache");
            ctx.Response.Headers.Add("Connection", "keep-alive");
            ctx.Response.Headers.Add("Mcp-Session-Id", clientId);
            ctx.Response.StatusCode = 200;

            var client = new SseClient
            {
                Id = clientId,
                Writer = new StreamWriter(ctx.Response.OutputStream, Encoding.UTF8) { AutoFlush = false },
                Outgoing = new ConcurrentQueue<JObject>(),
                Signal = new SemaphoreSlim(0, int.MaxValue),
                LogLevel = MCPSettings.MCPLogLevel
            };
            _sseClients.TryAdd(clientId, client);

            Log($"Streamable session connected: {clientId}");

            var session = new McpSession(this, client);

            // Start pumping first so progress/log notifications queued during request
            // processing are flushed in order ahead of the final response. The pump owns
            // the writer and cleans up when the connection breaks or the server stops.
            _ = Task.Run(async () =>
            {
                try { await RunSsePumpAsync(client); }
                catch (Exception ex) { Catch.Log("StreamPump", ex); }
                finally
                {
                    _sseClients.TryRemove(clientId, out _);
                    try { client.Signal.Dispose(); } catch { }
                    try { client.Writer.Dispose(); } catch { }
                    Log($"Streamable session disconnected: {clientId}");
                }
            });

            JObject response = await ProcessJsonRpcAsync(request, session);
            if (response != null && request["id"] != null)
            {
                if (response["id"] == null)
                    response["id"] = request["id"];
                client.Outgoing.Enqueue(response);
                try { client.Signal.Release(); } catch (Exception ex) { Catch.Log("Stream.Response", ex); }
            }
            // A pure notification gets no response; the stream stays open for
            // server-initiated messages until the client disconnects or the server stops.
        }

        /// <summary>One-shot JSON-RPC (legacy POST /messages, or streamable-negotiation that
        /// did not ask for SSE). Notifications go to the session's SSE stream when one exists.</summary>
        private async Task HandleOneShotRequestAsync(HttpListenerContext ctx, JObject request)
        {
            string sessionId = ctx.Request.QueryString["sessionId"];
            if (string.IsNullOrEmpty(sessionId))
                sessionId = ctx.Request.Headers["Mcp-Session-Id"];
            var session = sessionId != null ? new McpSession(this, null, sessionId) : null;

            JObject response = await ProcessJsonRpcAsync(request, session);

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

        private static async Task<string> ReadBodyAsync(HttpListenerContext ctx)
        {
            long declared = ctx.Request.ContentLength64;
            if (declared > MCPSettings.MaxBodyBytes)
                throw new BodyTooLargeException();

            using (var reader = new StreamReader(ctx.Request.InputStream, ResolveRequestEncoding(ctx)))
            {
                var sb = new StringBuilder((int)Math.Min(declared > 0 ? declared : 8192, 65536));
                char[] buffer = new char[8192];
                int total = 0;
                int read;
                while ((read = await reader.ReadAsync(buffer, 0, buffer.Length)) > 0)
                {
                    total += read;
                    if (total > MCPSettings.MaxBodyBytes)
                        throw new BodyTooLargeException();
                    sb.Append(buffer, 0, read);
                }
                return sb.ToString();
            }
        }

        private sealed class BodyTooLargeException : Exception
        {
        }

        /// <summary>
        /// HttpListenerRequest.ContentEncoding never returns null and defaults to the
        /// ANSI codepage when the Content-Type header has no charset, which garbles
        /// UTF-8 bodies containing non-ASCII (e.g. Cyrillic in a tool argument).
        /// Parse the declared charset and default to UTF-8.
        /// </summary>
        private static Encoding ResolveRequestEncoding(HttpListenerContext ctx)
        {
            try
            {
                string ct = ctx.Request.ContentType;
                if (!string.IsNullOrEmpty(ct))
                {
                    int idx = ct.IndexOf("charset=", StringComparison.OrdinalIgnoreCase);
                    if (idx >= 0)
                    {
                        string cs = ct.Substring(idx + 8).Trim().Trim('"', ';', ' ');
                        if (cs.Length > 0)
                            return Encoding.GetEncoding(cs);
                    }
                }
            }
            catch (Exception ex) { Catch.Log("ResolveRequestEncoding", ex); }
            return Encoding.UTF8;
        }

        /// <summary>
        /// Handle to the MCP session that issued a request, used to deliver
        /// server-initiated notifications (progress, logging) to that session.
        /// </summary>
        private sealed class McpSession
        {
            private readonly MCPServer _server;
            private readonly SseClient _client;   // direct streamable session
            private readonly string _sessionId;   // legacy session id (SSE client)

            public McpSession(MCPServer server, SseClient client, string sessionId = null)
            {
                _server = server;
                _client = client;
                _sessionId = sessionId;
            }

            public string Id => _client != null ? _client.Id : _sessionId;

            /// <summary>The underlying transport client, or null for a stateless one-shot session.</summary>
            public SseClient Resolve()
            {
                if (_client != null) return _client;
                if (_sessionId != null && _server._sseClients.TryGetValue(_sessionId, out SseClient c)) return c;
                return null;
            }

            public string GetProtocolVersion()
            {
                SseClient c = Resolve();
                return c?.ProtocolVersion;
            }

            public void SetProtocolVersion(string version)
            {
                SseClient c = Resolve();
                if (c != null && !string.IsNullOrEmpty(version)) c.ProtocolVersion = version;
            }

            public JObject GetClientCapabilities()
            {
                return Resolve()?.ClientCapabilities;
            }

            public void SetClientCapabilities(JObject capabilities)
            {
                SseClient c = Resolve();
                if (c != null && capabilities != null) c.ClientCapabilities = capabilities;
            }

            /// <summary>Registers a subscriptions/listen filter so list-changed notifications flow here.</summary>
            public void SetSubscription(JObject filter, JToken subscriptionId)
            {
                SseClient c = Resolve();
                if (c == null) return;
                c.SubscriptionFilter = filter ?? new JObject();
                c.SubscriptionId = subscriptionId;
            }

            public void Send(JObject message)
            {
                if (message == null) return;
                if (_client != null)
                {
                    _client.Outgoing.Enqueue(message);
                    try { _client.Signal.Release(); }
                    catch (Exception ex) { Catch.Log("Session.Send", ex); }
                }
                else if (_sessionId != null)
                {
                    _server.SendToClient(_sessionId, message);
                }
            }

            /// <summary>Applies the MCP logging/setLevel notification to this session.</summary>
            public void SetLogLevel(string level)
            {
                if (string.IsNullOrWhiteSpace(level)) return;
                SseClient client = _client;
                if (client == null && _sessionId != null)
                    _server._sseClients.TryGetValue(_sessionId, out client);
                if (client != null)
                    client.LogLevel = level.Trim().ToLowerInvariant();
            }
        }

        private async Task<JObject> ProcessJsonRpcAsync(JObject request, McpSession session)
        {
            string method = request["method"]?.ToString();
            JToken id = request["id"];
            JToken @params = request["params"];

            if (request["jsonrpc"]?.ToString() != "2.0")
                return CreateErrorResponse(id, -32600, "Invalid Request: jsonrpc must be 2.0");

            RequestContext ctx;
            JObject response;

            if (method == "initialize")
            {
                // Legacy handshake (protocol <= 2025-11-25 still requires it).
                ctx = RequestContext.ForInitialize(session, @params);
                response = HandleInitialize(id, @params, ctx);
            }
            else
            {
                ctx = RequestContext.ForRequest(session, @params);
                if (ctx.UnsupportedVersion != null)
                    return CreateUnsupportedVersionError(id, ctx.UnsupportedVersion);

                switch (method)
                {
                    case "server/discover":
                        response = HandleDiscover(id, ctx);
                        break;
                    case "notifications/initialized":
                    case "notifications/roots/list_changed":
                        return null;
                    case "notifications/cancelled":
                        CancelInflightRequest(session, @params);
                        return null;
                    case "logging/setLevel":
                        session?.SetLogLevel(@params?["level"]?.ToString());
                        return null;
                    case "tools/list":
                        response = HandleToolsList(id, @params);
                        break;
                    case "tools/call":
                        response = await HandleToolCallAsync(id, @params, session, ctx);
                        break;
                    case "resources/list":
                        response = HandleResourcesList(id, @params);
                        break;
                    case "resources/templates":
                    case "resources/templates/list":
                        response = HandleResourcesTemplates(id, @params);
                        break;
                    case "resources/read":
                        response = HandleResourcesRead(id, @params, ctx);
                        break;
                    case "resources/subscribe":
                        response = HandleResourcesSubscribe(id, @params, session, true);
                        break;
                    case "resources/unsubscribe":
                        response = HandleResourcesSubscribe(id, @params, session, false);
                        break;
                    case "prompts/list":
                        response = HandlePromptsList(id, @params);
                        break;
                    case "prompts/get":
                        response = HandlePromptsGet(id, @params, ctx);
                        break;
                    case "completion/complete":
                        response = HandleCompletion(id, @params);
                        break;
                    case "roots/list":
                        response = HandleRootsList(id, @params);
                        break;
                    case "subscriptions/listen":
                        response = HandleSubscriptionsListen(id, @params, session);
                        break;
                    case "tasks/get":
                        response = HandleTasksGet(id, @params);
                        break;
                    case "tasks/update":
                        response = HandleTasksUpdate(id, @params);
                        break;
                    case "tasks/cancel":
                        response = HandleTasksCancel(id, @params);
                        break;
                    case "ping":
                        response = CreateResultResponse(id, new JObject());
                        break;
                    default:
                        return CreateErrorResponse(id, -32601, $"Method not found: {method}");
                }
            }

            ApplyResultEnvelope(response, method, ctx);
            return response;
        }

        private JObject HandleInitialize(JToken id, JToken @params, RequestContext ctx)
        {
            string negotiated = McpProtocol.Negotiate(@params?["protocolVersion"]?.ToString());
            ctx.Session?.SetProtocolVersion(negotiated);
            JObject clientCaps = @params?["capabilities"] as JObject;
            if (clientCaps != null) ctx.Session?.SetClientCapabilities(clientCaps);

            var result = new JObject
            {
                ["protocolVersion"] = negotiated,
                ["capabilities"] = McpProtocol.CreateCapabilities(),
                ["serverInfo"] = McpProtocol.CreateServerInfo(),
                ["instructions"] = McpProtocol.Instructions()
            };
            return CreateResultResponse(id, result);
        }

        /// <summary>
        /// <c>server/discover</c> (2026-07-28): advertises the supported protocol
        /// revisions, capabilities and identity so stateless clients can negotiate
        /// up front (and STDIO clients can probe backward compatibility).
        /// </summary>
        private JObject HandleDiscover(JToken id, RequestContext ctx)
        {
            var result = new JObject
            {
                ["supportedVersions"] = JArray.FromObject(McpProtocol.SupportedVersions),
                ["capabilities"] = McpProtocol.CreateCapabilities(),
                ["instructions"] = McpProtocol.Instructions()
            };
            return CreateResultResponse(id, result);
        }

        /// <summary>
        /// <c>subscriptions/listen</c> (2026-07-28): opens a long-lived notification
        /// channel. Replaces the HTTP GET endpoint and resources/subscribe. The
        /// channel is acknowledged immediately (tagged with the subscription id);
        /// the final <c>SubscriptionsListenResult</c> is sent only on graceful teardown.
        /// </summary>
        private JObject HandleSubscriptionsListen(JToken id, JToken @params, McpSession session)
        {
            if (session == null)
                return CreateErrorResponse(id, -32600, "subscriptions/listen requires a session transport");

            JObject requested = @params?["notifications"] as JObject;
            var accepted = new JObject();
            if (requested != null)
            {
                foreach (string key in new[] { "toolsListChanged", "promptsListChanged", "resourcesListChanged", "resourceSubscriptions" })
                {
                    JToken v = requested[key];
                    if (v != null) accepted[key] = v.DeepClone();
                }
            }
            session.SetSubscription(accepted, id);
            SseClient client = session.Resolve();
            if (client != null) client.SubscriptionAcknowledged = true;

            session.Send(new JObject
            {
                ["jsonrpc"] = "2.0",
                ["method"] = "notifications/subscriptions/acknowledged",
                ["params"] = new JObject { ["notifications"] = accepted },
                ["_meta"] = new JObject { [McpProtocol.MetaSubscriptionId] = id }
            });

            // No immediate result: the SubscriptionsListenResult is sent only when the
            // server tears the stream down, so the pump stays open for notifications.
            return null;
        }

        private JObject HandleTasksGet(JToken id, JToken @params)
        {
            string taskId = @params?["taskId"]?.ToString();
            if (string.IsNullOrEmpty(taskId))
                return CreateErrorResponse(id, -32602, "taskId is required");
            McpTask task = McpTaskManager.Get(taskId);
            if (task == null)
                return CreateErrorResponse(id, -32602, "Unknown or expired task: " + taskId);
            return CreateResultResponse(id, task.ToJson());
        }

        private JObject HandleTasksUpdate(JToken id, JToken @params)
        {
            string taskId = @params?["taskId"]?.ToString();
            if (string.IsNullOrEmpty(taskId))
                return CreateErrorResponse(id, -32602, "taskId is required");
            if (!McpTaskManager.Update(taskId, @params?["inputResponses"] as JObject))
                return CreateErrorResponse(id, -32602, "Unknown or expired task: " + taskId);
            return CreateResultResponse(id, new JObject());
        }

        private JObject HandleTasksCancel(JToken id, JToken @params)
        {
            string taskId = @params?["taskId"]?.ToString();
            if (string.IsNullOrEmpty(taskId))
                return CreateErrorResponse(id, -32602, "taskId is required");
            if (McpTaskManager.Cancel(taskId) == null)
                return CreateErrorResponse(id, -32602, "Unknown or expired task: " + taskId);
            return CreateResultResponse(id, new JObject());
        }

        // -------------------------------------------------------------- result envelope

        /// <summary>
        /// Applies the 2026-07-28 result envelope to a handler response: mandatory
        /// <c>resultType</c>, echoed <c>serverInfo</c> in <c>_meta</c> for stateless
        /// requests, and <c>ttlMs</c>/<c>cacheScope</c> for cacheable results.
        /// </summary>
        private static void ApplyResultEnvelope(JObject response, string method, RequestContext ctx)
        {
            if (response == null || response["result"] == null) return;
            JObject result = response["result"] as JObject;
            if (result == null) return;

            if (ctx != null && ctx.HasResultType && result["resultType"] == null)
                result["resultType"] = McpProtocol.ResultComplete;

            if (ctx != null && ctx.Stateless)
            {
                JObject meta = result["_meta"] as JObject;
                if (meta == null) { meta = new JObject(); result["_meta"] = meta; }
                if (meta[McpProtocol.MetaServerInfo] == null)
                    meta[McpProtocol.MetaServerInfo] = McpProtocol.CreateServerInfo();
            }

            long ttl;
            string scope;
            if (ctx != null && ctx.HasResultType && CachePolicyFor(method, out ttl, out scope))
            {
                result["ttlMs"] = ttl;
                result["cacheScope"] = scope;
            }
        }

        private static bool CachePolicyFor(string method, out long ttlMs, out string cacheScope)
        {
            switch (method)
            {
                case "server/discover": ttlMs = 3600000; cacheScope = "public"; return true;
                case "tools/list": ttlMs = 60000; cacheScope = "public"; return true;
                case "prompts/list": ttlMs = 60000; cacheScope = "public"; return true;
                case "resources/list": ttlMs = 30000; cacheScope = "public"; return true;
                case "resources/templates/list":
                case "resources/templates": ttlMs = 30000; cacheScope = "public"; return true;
                case "resources/read": ttlMs = 0; cacheScope = "private"; return true;
                default: ttlMs = 0; cacheScope = null; return false;
            }
        }

        /// <summary>
        /// Validates the 2026-07-28 Streamable HTTP request headers when the client
        /// supplies them. Absent headers are tolerated for backward compatibility;
        /// any header/value mismatch is a HeaderMismatchError (HTTP 400).
        /// </summary>
        private static string ValidateRequestHeaders(HttpListenerContext ctx, JObject request)
        {
            string method = request["method"]?.ToString();
            JToken @params = request["params"];

            string hdrVersion = ctx.Request.Headers["MCP-Protocol-Version"];
            string metaVersion = @params?["_meta"]?[McpProtocol.MetaProtocolVersion]?.ToString();
            if (!string.IsNullOrEmpty(hdrVersion))
            {
                if (!McpProtocol.IsSupportedVersion(hdrVersion))
                    return "Unsupported MCP-Protocol-Version header: " + hdrVersion;
                if (!string.IsNullOrEmpty(metaVersion) && !string.Equals(hdrVersion, metaVersion, StringComparison.Ordinal))
                    return "MCP-Protocol-Version header (" + hdrVersion + ") does not match _meta protocolVersion (" + metaVersion + ")";
            }

            string hdrMethod = ctx.Request.Headers["Mcp-Method"];
            if (!string.IsNullOrEmpty(hdrMethod) && !string.Equals(hdrMethod, method, StringComparison.Ordinal))
                return "Mcp-Method header (" + hdrMethod + ") does not match request method (" + method + ")";

            string hdrName = ctx.Request.Headers["Mcp-Name"];
            if (!string.IsNullOrEmpty(hdrName))
            {
                string paramName = @params?["name"]?.ToString();
                if (paramName != null && !string.Equals(hdrName, paramName, StringComparison.Ordinal))
                    return "Mcp-Name header (" + hdrName + ") does not match params.name (" + paramName + ")";
            }
            return null;
        }

        private static JObject CreateHeaderMismatchResponse(JToken id, string message)
        {
            return new JObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["error"] = new JObject
                {
                    ["code"] = McpProtocol.ErrHeaderMismatch,
                    ["message"] = message
                }
            };
        }

        private JObject CreateUnsupportedVersionError(JToken id, string requested)
        {
            return new JObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["error"] = new JObject
                {
                    ["code"] = McpProtocol.ErrUnsupportedProtocolVersion,
                    ["message"] = "Unsupported protocol version: " + requested,
                    ["data"] = new JObject
                    {
                        ["supported"] = JArray.FromObject(McpProtocol.SupportedVersions),
                        ["requested"] = requested
                    }
                }
            };
        }

        /// <summary>
        /// Per-request MCP context (2026-07-28 stateless envelope plus legacy
        /// initialize-derived state). Carries the negotiated protocol revision,
        /// client capabilities, and MRTR <c>inputResponses</c>/<c>requestState</c>.
        /// </summary>
        private sealed class RequestContext
        {
            public McpSession Session;
            public JObject Meta;
            public string ProtocolVersion;
            public JObject ClientCapabilities;
            public JObject InputResponses;
            public string RequestState;

            /// <summary>Set to the offending version when the request names an unsupported revision.</summary>
            public string UnsupportedVersion;

            public bool Stateless => McpProtocol.IsStateless(ProtocolVersion);
            public bool HasResultType => McpProtocol.HasResultType(ProtocolVersion);
            public bool SupportsElicitation => ClientCapabilities?["elicitation"] != null;
            public bool SupportsTasks => ClientCapabilities?["extensions"]?[McpProtocol.ExtTasks] != null;

            public static RequestContext ForInitialize(McpSession session, JToken @params)
            {
                return new RequestContext
                {
                    Session = session,
                    ProtocolVersion = McpProtocol.Negotiate(@params?["protocolVersion"]?.ToString()),
                    ClientCapabilities = @params?["capabilities"] as JObject
                };
            }

            public static RequestContext ForRequest(McpSession session, JToken @params)
            {
                var ctx = new RequestContext { Session = session };
                JObject meta = @params?["_meta"] as JObject;
                ctx.Meta = meta;

                string ver = meta?[McpProtocol.MetaProtocolVersion]?.ToString();
                if (!string.IsNullOrEmpty(ver) && !McpProtocol.IsSupportedVersion(ver))
                {
                    ctx.UnsupportedVersion = ver;
                    ctx.ProtocolVersion = MCPSettings.ProtocolVersion;
                }
                else if (!string.IsNullOrEmpty(ver))
                {
                    ctx.ProtocolVersion = ver;
                }
                else
                {
                    ctx.ProtocolVersion = session?.GetProtocolVersion() ?? "2025-03-26";
                }

                ctx.ClientCapabilities = meta?[McpProtocol.MetaClientCapabilities] as JObject
                    ?? session?.GetClientCapabilities();

                string level = meta?[McpProtocol.MetaLogLevel]?.ToString();
                if (!string.IsNullOrEmpty(level)) session?.SetLogLevel(level);

                ctx.InputResponses = @params?["inputResponses"] as JObject;
                ctx.RequestState = @params?["requestState"]?.ToString();
                return ctx;
            }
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

        private async Task<JObject> HandleToolCallAsync(JToken id, JToken @params, McpSession session, RequestContext ctx)
        {
            string toolName = @params?["name"]?.ToString();
            JToken arguments = @params?["arguments"];
            JToken progressToken = @params?["_meta"]?[McpProtocol.ProgressToken];

            if (string.IsNullOrEmpty(toolName))
                return CreateErrorResponse(id, -32602, "Tool name is required");

            MCPTool tool = MCPToolRegistry.GetTool(toolName);
            if (tool == null)
                return CreateErrorResponse(id, -32602, $"Unknown tool: {toolName}");

            // The request can be cancelled by the client via notifications/cancelled
            // (keyed by the JSON-RPC request id). Registered before execution so a
            // cancellation that races the call still wins.
            string requestId = id?.ToString();
            CancellationTokenSource cts = null;
            CancellationToken ct = CancellationToken.None;
            if (!string.IsNullOrEmpty(requestId))
            {
                cts = new CancellationTokenSource();
                RegisterInflight(session, requestId, cts);
                ct = cts.Token;
            }

            try
            {
                Dictionary<string, object> argsDict = JsonUtil.ToDictionary(arguments);

                // ---- approval gate ----------------------------------------------------
                // Destructive tools go through the approval gate when enabled. When the
                // MCP client declares the elicitation capability we use the 2026-07-28
                // Multi Round-Trip Request pattern (an elicitation input request) instead
                // of the in-panel broker; otherwise the panel broker is used as before.
                if (tool.RequiresApproval)
                {
                    bool useElicitation = MCPSettings.ApprovalMode == "ask"
                        && MCPSettings.ApprovalElicitation
                        && ctx != null && ctx.SupportsElicitation;
                    if (useElicitation)
                    {
                        bool? approved = EvaluateApprovalResponse(ctx);
                        if (approved == null)
                            return BuildApprovalInputRequired(id, toolName, argsDict);
                        if (!approved.Value)
                            return ErrorResult(id, "Error: destructive tool '" + toolName + "' was not approved.");
                    }
                    else if (!await ApprovalBroker.ShouldApprove(toolName, MCPTool.FormatArguments(argsDict)))
                    {
                        return ErrorResult(id, "Error: destructive tool '" + toolName + "' was not approved.");
                    }
                }

                // ---- Tasks extension: hand long-running tools back as a durable handle --
                if (tool.RunAsTask && MCPSettings.TaskToolsEnabled && ctx != null && ctx.SupportsTasks)
                {
                    McpTask task = McpTaskManager.Start(toolName,
                        token => ExecuteToolAsTaskAsync(tool, argsDict, token));
                    JObject taskJson = task.ToJson();
                    taskJson["resultType"] = McpProtocol.ResultTask;
                    return CreateResultResponse(id, taskJson);
                }

                // Progress notifications over the session's SSE stream (streamable HTTP
                // or legacy GET /sse), echoing the client-provided progressToken verbatim.
                Func<int, int, string, Task> progress = null;
                if (progressToken != null && session != null)
                {
                    progress = (current, total, message) =>
                    {
                        session.Send(new JObject
                        {
                            ["jsonrpc"] = "2.0",
                            ["method"] = "notifications/progress",
                            ["params"] = new JObject
                            {
                                ["progressToken"] = progressToken,
                                ["progress"] = current,
                                ["total"] = total,
                                ["message"] = message ?? ""
                            }
                        });
                        return Task.CompletedTask;
                    };
                }

                if (progress != null) await progress(0, 1, "starting " + toolName);

                ToolResult result;
                if (tool.AsyncHandler != null)
                {
                    result = await tool.AsyncHandler(argsDict,
                        (c, t, m) => progress != null ? progress(c, t, m) : Task.CompletedTask,
                        ct);
                }
                else
                {
                    // Run synchronous handlers off the request thread so one long call
                    // does not stall the accept/processing pipeline. The cancellation
                    // token only prevents a not-yet-started call; long-running sync
                    // handlers cannot be interrupted mid-execution.
                    result = await Task.Run(() => tool.Handler(argsDict), ct);
                }

                if (progress != null) await progress(1, 1, "done");

                return CreateResultResponse(id, BuildCallToolResultJObject(tool, result));
            }
            catch (OperationCanceledException)
            {
                // Per the MCP spec a cancelled request gets no response; the stream stays
                // open for later requests. The in-flight registry entry is removed below.
                ServerLog.Write("MCP", "tools/call '" + toolName + "' cancelled by client (request " + requestId + ")");
                return null;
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
            finally
            {
                if (cts != null)
                {
                    UnregisterInflight(session, requestId);
                    try { cts.Dispose(); } catch (Exception ex) { Catch.Log("HandleToolCall.Cts", ex); }
                }
            }
        }

        /// <summary>Builds a CallToolResult, attaching structuredContent when the tool
        /// declares an output schema and the payload parses as JSON.</summary>
        private static JObject BuildCallToolResultJObject(MCPTool tool, ToolResult result)
        {
            var content = new JArray
            {
                new JObject { ["type"] = "text", ["text"] = result.ToString() }
            };
            var obj = new JObject { ["content"] = content };
            if (result.IsError)
            {
                obj["isError"] = true;
            }
            else if (tool.OutputSchema != null)
            {
                JToken structured = TryParseStructured(result.Text);
                if (structured != null) obj["structuredContent"] = structured;
            }
            return obj;
        }

        /// <summary>Parses a tool payload into a structured content value (object/array only).</summary>
        private static JToken TryParseStructured(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            string t = text.TrimStart();
            if (t.Length == 0 || (t[0] != '{' && t[0] != '[')) return null;
            try
            {
                JToken parsed = JToken.Parse(text);
                return (parsed is JObject || parsed is JArray) ? parsed : null;
            }
            catch (Exception) { return null; }
        }

        /// <summary>Runs a tool as a background MCP task and yields its CallToolResult.</summary>
        private static async Task<JObject> ExecuteToolAsTaskAsync(MCPTool tool, Dictionary<string, object> argsDict, CancellationToken ct)
        {
            ToolResult result;
            if (tool.AsyncHandler != null)
                result = await tool.AsyncHandler(argsDict, (c, t, m) => Task.CompletedTask, ct);
            else
                result = await Task.Run(() => tool.Handler(argsDict), ct);
            return BuildCallToolResultJObject(tool, result);
        }

        private JObject ErrorResult(JToken id, string text)
        {
            return CreateResultResponse(id, new JObject
            {
                ["content"] = new JArray { new JObject { ["type"] = "text", ["text"] = text } },
                ["isError"] = true
            });
        }

        /// <summary>Reads the elicitation approval answer from a retried tools/call, or null when absent.</summary>
        private static bool? EvaluateApprovalResponse(RequestContext ctx)
        {
            JObject responses = ctx?.InputResponses;
            if (responses == null) return null;
            JObject r = responses["approval"] as JObject;
            if (r == null) return null;
            string action = r["action"]?.ToString();
            JObject content = r["content"] as JObject;
            JToken approveTok = content?["approve"];
            bool approve = approveTok != null && approveTok.Type == JTokenType.Boolean && approveTok.Value<bool>();
            return action == "accept" && approve;
        }

        /// <summary>
        /// Builds an <c>InputRequiredResult</c> (MRTR) that asks the client to elicit
        /// approval for a destructive tool call, carrying integrity-protected state.
        /// </summary>
        private JObject BuildApprovalInputRequired(JToken id, string toolName, Dictionary<string, object> argsDict)
        {
            var elicit = new JObject
            {
                ["method"] = "elicitation/create",
                ["params"] = new JObject
                {
                    ["mode"] = "form",
                    ["message"] = "Approve destructive tool '" + toolName + "'? " + MCPTool.FormatArguments(argsDict),
                    ["requestedSchema"] = new JObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JObject
                        {
                            ["approve"] = new JObject
                            {
                                ["type"] = "boolean",
                                ["title"] = "Approve",
                                ["description"] = "Set true to run this destructive operation."
                            }
                        },
                        ["required"] = new JArray("approve")
                    }
                }
            };
            var result = new JObject
            {
                ["resultType"] = McpProtocol.ResultInputRequired,
                ["inputRequests"] = new JObject { ["approval"] = elicit },
                ["requestState"] = McpProtocol.ProtectState(new JObject { ["tool"] = toolName })
            };
            return CreateResultResponse(id, result);
        }

        /// <summary>
        /// Registers an in-flight tools/call so notifications/cancelled can abort it.
        /// Keyed by the bare request id (works across every transport, including
        /// streamable sessions that are recreated per request) and, when known, by the
        /// session-scoped id so a colliding id from another client cannot be matched.
        /// </summary>
        private void RegisterInflight(McpSession session, string requestId, CancellationTokenSource cts)
        {
            if (string.IsNullOrEmpty(requestId)) return;
            _inflight[requestId] = cts;
            string qualified = session?.Id;
            if (!string.IsNullOrEmpty(qualified))
                _inflight[qualified + "|" + requestId] = cts;
        }

        private void UnregisterInflight(McpSession session, string requestId)
        {
            if (string.IsNullOrEmpty(requestId)) return;
            _inflight.TryRemove(requestId, out _);
            string qualified = session?.Id;
            if (!string.IsNullOrEmpty(qualified))
                _inflight.TryRemove(qualified + "|" + requestId, out _);
        }

        /// <summary>Aborts the in-flight tools/call named by the cancelled notification.</summary>
        private void CancelInflightRequest(McpSession session, JToken @params)
        {
            try
            {
                string requestId = @params?["requestId"]?.ToString();
                if (string.IsNullOrEmpty(requestId)) return;

                CancellationTokenSource cts = null;
                string qualified = session?.Id;
                if (!string.IsNullOrEmpty(qualified) && !_inflight.TryGetValue(qualified + "|" + requestId, out cts))
                    cts = null;
                if (cts == null)
                    _inflight.TryGetValue(requestId, out cts);
                if (cts == null) return;

                try { cts.Cancel(); } catch (Exception ex) { Catch.Log("CancelInflight.Cancel", ex); }
                ServerLog.Write("MCP", "cancelled in-flight request " + requestId);
            }
            catch (Exception ex)
            {
                Catch.Log("CancelInflight", ex);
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
                    ["title"] = "Altium design context",
                    ["mimeType"] = AgentContext.ResourceMime
                });
            }
            foreach (string alias in AgentSkills.ListReferenceIds())
            {
                resources.Add(new JObject
                {
                    ["uri"] = "altium://reference/" + alias,
                    ["name"] = alias,
                    ["title"] = "Engineering reference: " + alias,
                    ["mimeType"] = "text/markdown"
                });
            }
            return CreateResultResponse(id, new JObject { ["resources"] = resources });
        }

        private JObject HandleResourcesTemplates(JToken id, JToken @params)
        {
            return CreateResultResponse(id, new JObject
            {
                ["resourceTemplates"] = new JArray
                {
                    new JObject
                    {
                        ["uriTemplate"] = "altium://docs/{topic}",
                        ["name"] = "altium-docs",
                        ["title"] = "Altium documentation search",
                        ["description"] = "Searches the offline Altium Designer documentation cache for the given topic and returns matching articles.",
                        ["mimeType"] = "text/plain"
                    },
                    new JObject
                    {
                        ["uriTemplate"] = "altium://reference/{topic}",
                        ["name"] = "altium-reference",
                        ["title"] = "Engineering reference",
                        ["description"] = "Returns an engineering reference skill by topic: standards/fabrication data (standards, ipc-2221, e-series, trace-current), electrical formulas (calc, impedance, rc-filter), component selection heuristics, DFM checklist, power/high-speed/rules workflows.",
                        ["mimeType"] = "text/markdown"
                    }
                }
            });
        }

        private JObject HandleResourcesRead(JToken id, JToken @params, RequestContext ctx)
        {
            string uri = @params?["uri"]?.ToString();
            if (string.IsNullOrEmpty(uri))
                return CreateErrorResponse(id, -32602, "uri is required");

            if (uri.Equals(AgentContext.ResourceUri, StringComparison.OrdinalIgnoreCase))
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

            const string docsPrefix = "altium://docs/";
            if (uri.StartsWith(docsPrefix, StringComparison.OrdinalIgnoreCase))
            {
                string topic = Uri.UnescapeDataString(uri.Substring(docsPrefix.Length)).Trim();
                if (topic.Length == 0)
                    return CreateErrorResponse(id, -32602, "Empty docs topic");
                string text;
                try
                {
                    text = AltiumHelper.DocsSearch(topic, 5);
                }
                catch (Exception ex)
                {
                    Catch.Log("HandleResourcesRead.Docs", ex);
                    return CreateResultResponse(id, new JObject
                    {
                        ["contents"] = new JArray
                        {
                            new JObject { ["uri"] = uri, ["mimeType"] = "text/plain", ["text"] = "Error: " + ex.Message }
                        }
                    });
                }
                return CreateResultResponse(id, new JObject
                {
                    ["contents"] = new JArray
                    {
                        new JObject { ["uri"] = uri, ["mimeType"] = "text/plain", ["text"] = text }
                    }
                });
            }

            const string refPrefix = "altium://reference/";
            if (uri.StartsWith(refPrefix, StringComparison.OrdinalIgnoreCase))
            {
                string topic = Uri.UnescapeDataString(uri.Substring(refPrefix.Length)).Trim();
                if (topic.Length == 0)
                    return CreateErrorResponse(id, -32602, "Empty reference topic");
                string text = AgentSkills.SkillReference(topic);
                bool isError = text.StartsWith("Error:", StringComparison.Ordinal);
                return CreateResultResponse(id, new JObject
                {
                    ["contents"] = new JArray
                    {
                        new JObject { ["uri"] = uri, ["mimeType"] = "text/markdown", ["text"] = text }
                    }
                });
            }

            return CreateErrorResponse(id, -32602, "Unknown resource: " + uri);
        }

        /// <summary>
        /// Legacy <c>resources/subscribe</c> / <c>resources/unsubscribe</c> (removed in
        /// 2026-07-28 in favour of <c>subscriptions/listen</c> but still served here).
        /// Registers the URI in the session's subscription filter so
        /// <c>notifications/resources/updated</c> is delivered on the session stream.
        /// </summary>
        private JObject HandleResourcesSubscribe(JToken id, JToken @params, McpSession session, bool subscribe)
        {
            string uri = @params?["uri"]?.ToString();
            if (string.IsNullOrEmpty(uri))
                return CreateErrorResponse(id, -32602, "uri is required");

            SseClient client = session?.Resolve();
            if (client == null)
                return CreateResultResponse(id, new JObject());

            JObject filter = client.SubscriptionFilter ?? new JObject();
            var uris = filter["resourceSubscriptions"] as JArray ?? new JArray();
            var updated = new JArray();
            foreach (JToken t in uris)
                if (!string.Equals(t.ToString(), uri, StringComparison.Ordinal)) updated.Add(t);
            if (subscribe) updated.Add(uri);
            filter["resourceSubscriptions"] = updated;
            client.SubscriptionFilter = filter;
            if (client.SubscriptionId == null) client.SubscriptionId = id;

            return CreateResultResponse(id, new JObject());
        }

        private JObject HandleCompletion(JToken id, JToken @params)
        {
            return CreateResultResponse(id, new JObject
            {
                ["completion"] = new JObject
                {
                    ["values"] = new JArray(),
                    ["total"] = 0,
                    ["hasMore"] = false
                }
            });
        }

        private JObject HandleRootsList(JToken id, JToken @params)
        {
            var roots = new JArray();
            try
            {
                string project = (string)MainThreadDispatcher.InvokeOrThrow(() => AltiumHelper.GetCurrentProjectName());
                if (!string.IsNullOrEmpty(project) && project != "(no project)")
                {
                    string dir = System.IO.Path.GetDirectoryName(project);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        roots.Add(new JObject
                        {
                            ["uri"] = new Uri(dir).AbsoluteUri,
                            ["name"] = System.IO.Path.GetFileNameWithoutExtension(project)
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                Catch.Log("HandleRootsList", ex);
            }
            return CreateResultResponse(id, new JObject { ["roots"] = roots });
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
                    ["title"] = PromptTitle(kvp.Key),
                    ["description"] = kvp.Value.Length > 120 ? kvp.Value.Substring(0, 120) + "..." : kvp.Value
                });
            }
            return CreateResultResponse(id, new JObject { ["prompts"] = arr });
        }

        /// <summary>Human-friendly prompt title derived from the kebab-case prompt name.</summary>
        private static string PromptTitle(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            var sb = new StringBuilder();
            foreach (string part in name.Split('-'))
            {
                if (part.Length == 0) continue;
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(char.ToUpperInvariant(part[0]));
                if (part.Length > 1) sb.Append(part.Substring(1));
            }
            return sb.ToString();
        }

        private JObject HandlePromptsGet(JToken id, JToken @params, RequestContext ctx)
        {
            string name = @params?["name"]?.ToString();
            if (string.IsNullOrEmpty(name) || !PromptTemplates.TryGetValue(name, out string template))
                return CreateErrorResponse(id, -32602, "Unknown prompt: " + name);

            // Prompt arguments (e.g. { "sheetName": "MCU" }) are appended so clients can
            // template the prompt without the server parsing every placeholder.
            string text = template;
            JObject args = @params?["arguments"] as JObject;
            if (args != null && args.Count > 0)
                text += "\n\nArguments: " + args.ToString(Formatting.None);

            return CreateResultResponse(id, new JObject
            {
                ["description"] = template,
                ["messages"] = new JArray
                {
                    new JObject
                    {
                        ["role"] = "user",
                        ["content"] = new JObject { ["type"] = "text", ["text"] = text }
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

        // ------------------------------------------------------------------ logging capability

        /// <summary>
        /// Forwards plugin log lines to connected clients that have enabled logging.
        /// Severity is inferred from the subsystem: "CAUGHT" lines are errors, the
        /// remaining subsystems are info. Called from <see cref="ServerLog"/> under its
        /// lock; this handler must be re-entrant and lock-free.
        /// </summary>
        private void OnServerLog(string source, string message)
        {
            if (_sseClients.Count == 0) return;
            string severity = string.Equals(source, "CAUGHT", StringComparison.OrdinalIgnoreCase) ? "error" : "info";
            var note = new JObject
            {
                ["jsonrpc"] = "2.0",
                ["method"] = "notifications/message",
                ["params"] = new JObject
                {
                    ["level"] = severity,
                    ["logger"] = string.IsNullOrEmpty(source) ? "server" : source,
                    ["data"] = message
                }
            };
            foreach (var kvp in _sseClients)
            {
                if (ShouldForward(kvp.Value.LogLevel, severity))
                {
                    kvp.Value.Outgoing.Enqueue(note);
                    try { kvp.Value.Signal.Release(); }
                    catch (Exception ex) { Catch.Log("OnServerLog", ex); }
                }
            }
        }

        private static bool ShouldForward(string clientLevel, string severity)
        {
            if (string.IsNullOrEmpty(clientLevel) || clientLevel == "none") return false;
            int cRank = Rank(clientLevel);
            int sRank = Rank(severity);
            return cRank <= sRank; // lower rank = more verbose, forwards everything at/above the level
        }

        private static int Rank(string level)
        {
            switch ((level ?? "").ToLowerInvariant())
            {
                case "debug": return 0;
                case "info": return 1;
                case "warning": case "warn": return 2;
                case "error": return 3;
                default: return 4;
            }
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
            /// <summary>MCP logging level for this session ("none"/"debug"/"info"/"warning"/"error").</summary>
            public string LogLevel { get; set; }

            /// <summary>Negotiated protocol revision for this session (initialize / stateless _meta).</summary>
            public string ProtocolVersion { get; set; }

            /// <summary>Client capabilities (from initialize params or per-request <c>_meta</c>).</summary>
            public JObject ClientCapabilities { get; set; }

            /// <summary>Opt-in notification filter for a subscriptions/listen stream, or null.</summary>
            public JObject SubscriptionFilter { get; set; }

            /// <summary>JSON-RPC id of the subscriptions/listen request (tags its notifications).</summary>
            public JToken SubscriptionId { get; set; }

            /// <summary>True once the subscriptions/listen acknowledgement has been sent.</summary>
            public bool SubscriptionAcknowledged { get; set; }
        }
    }
}
