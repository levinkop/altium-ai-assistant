using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AI.Assistant;

public static class ProviderStreamTests
{
    private static void Check(string type, string events, bool success, string expectedArguments = null)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
        {
            var server = Task.Run(async () =>
            {
                using (var socket = await listener.AcceptTcpClientAsync())
                using (var stream = socket.GetStream())
                using (var reader = new StreamReader(stream, Encoding.UTF8, false, 1024, true))
                {
                    int length = 0;
                    string line;
                    while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync()))
                        if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                            length = int.Parse(line.Substring(15).Trim());
                    var buffer = new char[length];
                    int read = 0;
                    while (read < length)
                    {
                        int count = await reader.ReadAsync(buffer, read, length - read);
                        if (count == 0) throw new EndOfStreamException();
                        read += count;
                    }
                    byte[] body = Encoding.UTF8.GetBytes(events);
                    byte[] header = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(header, 0, header.Length);
                    await stream.WriteAsync(body, 0, body.Length);
                }
            });
            try
            {
                var profile = new AgentProfile { Type = type, Base = "http://127.0.0.1:" + port, Model = "contract-test" };
                var result = new LLMClient().ChatStreamAsync(profile,
                    new List<ChatMessage> { new ChatMessage { Role = "user", Content = "test" } },
                    null, deadline.Token, text => Task.FromResult(0)).GetAwaiter().GetResult();
                if ((result.Error == null) != success || (!success && result.Message != null))
                    throw new Exception("Provider accepted an incomplete response or rejected a completed one: " + type + " " + result.Error);
                if (expectedArguments != null && (result.Message.ToolCalls == null || result.Message.ToolCalls.Count != 1 ||
                    result.Message.ToolCalls[0].FunctionName != "sch_lib_add_symbol" ||
                    result.Message.ToolCalls[0].FunctionArguments != expectedArguments))
                    throw new Exception("Fragmented tool arguments were lost or changed: " + type);
                server.GetAwaiter().GetResult();
            }
            finally { listener.Stop(); }
        }
    }

    public static int Run()
    {
        string open = "data: {\"choices\":[{\"delta\":{\"content\":\"OK\"}}]}\n\n";
        Check("openai", open + "data: [DONE]\n\n", true);
        Check("openai", open, false);
        Check("openai", open + "data: {\"choices\":[{\"finish_reason\":\"length\"}]}\n\n", false);
        Check("openai", "data: {broken}\n\n" + "data: [DONE]\n\n", false);
        Check("openai", "data: {\"error\":{\"message\":\"failure\"}}\n\n", false);
        string anthropic = "event: content_block_delta\ndata: {\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"OK\"}}\n\n";
        Check("anthropic", anthropic + "event: message_stop\ndata: {\"type\":\"message_stop\"}\n\n", true);
        Check("anthropic", anthropic, false);
        Check("anthropic", anthropic + "event: message_delta\ndata: {\"delta\":{\"stop_reason\":\"max_tokens\"}}\n\nevent: message_stop\ndata: {}\n\n", false);
        Check("anthropic", "event: error\ndata: {\"error\":{\"message\":\"failure\"}}\n\n", false);
        string tool = "data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"call_1\",\"function\":{\"name\":\"sch_lib_add_symbol\",\"arguments\":\"{\\\"name\\\":\"}}]}}]}\n\n" +
            "data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"function\":{\"arguments\":\"\\\"U\\\"}\"}}]}}]}\n\n";
        Check("openai", tool + "data: [DONE]\n\n", true, "{\"name\":\"U\"}");
        Check("openai", tool, false);
        Check("openai", "data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"call_1\",\"function\":{\"name\":\"sch_lib_add_symbol\",\"arguments\":\"{\"}}]}}]}\n\ndata: [DONE]\n\n", false);
        return 12;
    }
}
