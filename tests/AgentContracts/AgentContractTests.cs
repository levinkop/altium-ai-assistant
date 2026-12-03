using System;
using System.Collections.Generic;
using System.Reflection;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using AI.Assistant;
using DXP;
using SCH;
using IMessage = System.Runtime.Remoting.Messaging.IMessage;

// Host-free contract tests. These proxies model SDK contracts, not Altium editor behavior.
public static class AgentContractTests
{
    private sealed class SdkProxy : RealProxy
    {
        public readonly List<Tuple<string, object[]>> Calls = new List<Tuple<string, object[]>>();
        public readonly Dictionary<int, IPoint> Vertices = new Dictionary<int, IPoint>();
        public int Count;
        public bool CorruptReadback;
        public SdkProxy(Type type) : base(type) { }
        public override IMessage Invoke(IMessage message)
        {
            var call = (IMethodCallMessage)message;
            Calls.Add(Tuple.Create(call.MethodName, (object[])call.Args.Clone()));
            object result = null;
            switch (call.MethodName)
            {
                case "SetState_VerticesCount": Count = (int)call.Args[0]; Vertices.Clear(); break;
                case "GetState_VerticesCount": result = Count; break;
                case "SetState_Vertex":
                    int index = (int)call.Args[0];
                    if (index < 1 || index > Count)
                        return new ReturnMessage(new IndexOutOfRangeException("Vertices must be 1-based."), call);
                    Vertices[index] = (IPoint)call.Args[1];
                    break;
                case "Internal_GetState_Vertex":
                    result = CorruptReadback ? new Point() : Vertices[(int)call.Args[0]];
                    break;
            }
            return new ReturnMessage(result, null, 0, call.LogicalCallContext, call);
        }
    }

    private static object Invoke(string name, params object[] args)
    {
        return typeof(AltiumHelper).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, args);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static AgentManager SessionManager(string path)
    {
        // Avoid the public constructor, which reads the real user's profiles and sessions.
        var manager = (AgentManager)FormatterServices.GetUninitializedObject(typeof(AgentManager));
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(AgentManager).GetField("_sessionsLock", flags).SetValue(manager, new object());
        typeof(AgentManager).GetField("_conversations", flags).SetValue(manager, new List<AgentConversation>());
        typeof(AgentManager).GetField("_sessionsPath", flags).SetValue(manager, path);
        return manager;
    }

    private static int TestSessions()
    {
        string directory = Path.Combine(Path.GetTempPath(), "AI.Assistant.Session.Tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string path = Path.Combine(directory, "sessions.json");
            var manager = SessionManager(path);
            var info = manager.CreateSession();
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var conversations = (List<AgentConversation>)typeof(AgentManager).GetField("_conversations", flags).GetValue(manager);
            var conversation = conversations[0];
            conversation.Messages.Add(new ChatMessage { Role = "user", Content = "Remember this conversation" });
            conversation.SavedMessages = new List<ChatMessage>(conversation.Messages);
            manager.SaveSessionDisplay(info.Id, "Restored session", new List<AI.Assistant.Controls.SessionMessageInfo> {
                new AI.Assistant.Controls.SessionMessageInfo { Kind = "user", Text = "Remember this conversation" } });
            var restored = SessionManager(path);
            typeof(AgentManager).GetMethod("LoadSessions", flags).Invoke(restored, null);
            var saved = restored.Sessions[0];
            Assert(saved.Id == info.Id && saved.Name == "Restored session" && saved.Messages[0].Text == "Remember this conversation",
                "Saved session display did not survive reloading.");
            var restoredConversation = ((List<AgentConversation>)typeof(AgentManager).GetField("_conversations", flags).GetValue(restored))[0];
            Assert(restoredConversation.Messages.Count == 1 && restored.ActiveSessionId == info.Id,
                "Conversation history or active session was lost.");
            restoredConversation.RunLock.Wait();
            try
            {
                restored.ResetSession(info.Id);
                Assert(restoredConversation.Messages.Count == 1, "Reset changed a running conversation.");
            }
            finally { restoredConversation.RunLock.Release(); }
            restored.ResetSession(info.Id);
            Assert(restoredConversation.Messages.Count == 0 && restoredConversation.SavedMessages.Count == 0 &&
                restored.Sessions[0].Messages.Count == 0, "Reset did not clear stored and displayed messages.");
            restored.CloseSession(info.Id);
            var closed = SessionManager(path);
            typeof(AgentManager).GetMethod("LoadSessions", flags).Invoke(closed, null);
            Assert(closed.Sessions.Count == 0, "Closed session was resurrected after reload.");
            return 5;
        }
        finally { Directory.Delete(directory, true); }
    }

    public static int Run()
    {
        int checks = 0;
        foreach (string bad in new[] {
            "not json", "null", "{}", "[null,[1,2]]", "[[1],[2,3]]",
            "[[1,2],[3,4,5]]", "[[1,2],[null,3]]", "[[1,2],[true,3]]",
            "[[1,2],[\"bad\",3]]", "[[1,2],[1e100,3]]", "[[1,2],[NaN,3]]" })
        {
            Assert(Invoke("ParsePoints", new Dictionary<string, object> { { "points", bad } }) == null,
                "Malformed geometry was accepted: " + bad);
            checks++;
        }
        var parsed = (List<double[]>)Invoke("ParsePoints", new Dictionary<string, object> {
            { "points", "[[0,0],[12.7,0],[12.7,-2.54]]" } });
        Assert(parsed.Count == 3 && parsed[0][0] == 0 && parsed[2][1] == -2.54, "Valid geometry changed.");
        checks++;

        foreach (string route in new[] { "null", "[[1,2],null]", "[[1,2],[3]]",
            "[[1,2],[3,4,\"NotALayer\"]]", "[[1,2],[3,4,\"Top Overlay\"]]",
            "[[1,2],[3,4,\"InternalPlane1\"]]", "[[1,2],[3,4,null]]", "[[1,2],[NaN,4]]" })
        {
            var args = new object[] { route, null, null, null };
            Assert(!(bool)Invoke("TryParseRouteWaypoints", args), "Invalid route accepted: " + route);
            checks++;
        }
        var routeArgs = new object[] { "[[1,2,\"Bottom\"],[3,4],[3,4,\"Top Layer\"],[5,6]]", null, null, null };
        Assert((bool)Invoke("TryParseRouteWaypoints", routeArgs), "Valid layer-change route rejected.");
        var routeLayers = (List<string>)routeArgs[2];
        Assert(routeLayers[0] == "BottomLayer" && routeLayers[1] == "BottomLayer" &&
            routeLayers[2] == "TopLayer" && routeLayers[3] == "TopLayer", "Routing layer inheritance changed.");
        checks++;
        foreach (string portIo in new[] { "input", "output", "bidirectional", "unspecified", "bidir" })
        {
            Assert((bool)Invoke("TryPortIo", new object[] { portIo, null }), "Valid port direction rejected.");
            checks++;
        }
        Assert(!(bool)Invoke("TryPortIo", new object[] { "inpt", null }), "Invalid port direction silently accepted.");
        checks++;

        foreach (string outline in new[] { "[[0,0],[1,0],[2,0]]",
            "[[0,0],[2,0],[2,2],[0,0]]", "[[0,0],[3,2],[0,3],[2,0]]",
            "[[0,0],[1,0],[1,1],[NaN,1]]" })
        {
            var vertices = (List<double[]>)Invoke("ParsePoints", new Dictionary<string, object> { { "points", outline } });
            Assert(vertices == null || Invoke("ValidateBoardOutline", vertices) != null, "Invalid outline accepted: " + outline);
            checks++;
        }
        Assert(Invoke("ValidateBoardOutline", new List<double[]> {
            new double[] {0,0}, new double[] {4,0}, new double[] {4,3}, new double[] {2,1}, new double[] {0,3} }) == null,
            "Valid concave outline rejected.");
        checks++;

        var polygon = new SdkProxy(typeof(ISch_Polygon));
        var points = new List<Point> { new Point { X = 120, Y = 340 },
            new Point { X = 220, Y = 340 }, new Point { X = 220, Y = 440 } };
        Invoke("SetSchVertexLocations", polygon.GetTransparentProxy(), points);
        Assert(polygon.Vertices.Count == 3 && polygon.Vertices[1].GetX() == 120 &&
            polygon.Vertices[3].GetY() == 440, "Polyline lost its first/last vertex.");
        checks++;
        polygon.CorruptReadback = true;
        bool rejected = false;
        try { Invoke("SetSchVertexLocations", polygon.GetTransparentProxy(), points); }
        catch (TargetInvocationException ex) { rejected = ex.InnerException is InvalidOperationException; }
        Assert(rejected, "Corrupt geometry readback must fail.");
        checks++;

        var model = new SdkProxy(typeof(ISch_Implementation));
        Invoke("ConfigureFootprintModel", model.GetTransparentProxy(), "QFN32", @"C:\Libs\Parts.PcbLib");
        var link = model.Calls.Find(c => c.Item1 == "AddDataFileLink");
        Assert(link != null && (string)link.Item2[0] == "QFN32" &&
            (string)link.Item2[1] == @"C:\Libs\Parts.PcbLib" && (string)link.Item2[2] == "PCBLIB",
            "Footprint data-file link argument order is incorrect.");
        Assert(model.Calls.Exists(c => c.Item1 == "ClearAllDatafileLinks"), "Stale model links were retained.");
        checks++;

        Assert(MCPToolRegistry.GetTool("sch_add_no_erc") != null, "Documented No-ERC tool is missing.");
        Assert(MCPToolRegistry.GetTool("sch_list_wires").Description.Contains("Vertices"), "Wire readback contract is missing.");
        checks += 2;
        checks += TestSessions();
        foreach (string name in new[] { ".", "..", @"..\outside", @"folder\child", @"C:\outside", "file:stream" })
        {
            var resolved = typeof(DesignCheckpoint).GetMethod("ResolveCheckpointDir", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { name });
            Assert(resolved == null, "Checkpoint name escaped the checkpoint directory: " + name);
            checks++;
        }
        return checks;
    }
}
