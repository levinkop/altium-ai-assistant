using System;
using System.Collections.Generic;
using System.Reflection;
using System.IO;
using System.Linq;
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

    private static int TestSkillDiscovery()
    {
        string directory = Path.Combine(Path.GetTempPath(), "AI.Assistant.Skills.Tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(directory, "schematic"));
        Directory.CreateDirectory(Path.Combine(directory, "pcb", "routing"));
        try
        {
            File.WriteAllText(Path.Combine(directory, "capture.md"), "# Old flat copy\ndescription: obsolete");
            File.WriteAllText(Path.Combine(directory, "schematic", "capture.md"),
                "# Capture\ndescription: capture a circuit\ntopics: capture-alias\nrequires: legacy");
            File.WriteAllText(Path.Combine(directory, "pcb", "routing", "route.md"), "# Route\ndescription: route a net");
            File.WriteAllText(Path.Combine(directory, "legacy.md"), "# Legacy\ndescription: legacy flat skill");
            var scan = typeof(AgentSkills).GetMethod("ScanDirectory", BindingFlags.NonPublic | BindingFlags.Static);
            var skills = ((System.Collections.IEnumerable)scan.Invoke(null, new object[] { directory })).Cast<object>().ToList();
            Func<object, string, object> field = (item, name) => item.GetType().GetField(name).GetValue(item);
            Assert(skills.Count == 3, "Recursive discovery lost skills or duplicated a stable id.");
            var capture = skills.Single(s => (string)field(s, "Id") == "capture");
            Assert((string)field(capture, "Category") == "schematic" && (string)field(capture, "Title") == "Capture",
                "Categorized skill did not override its stale flat deployment copy.");
            Assert(((List<string>)field(capture, "Topics")).Contains("capture-alias") &&
                ((List<string>)field(capture, "Requires")).Contains("legacy"), "Nested skill metadata was lost.");
            Assert((string)field(skills.Single(s => (string)field(s, "Id") == "route"), "Category") == "pcb/routing",
                "Nested category path was not normalized.");
            Assert((string)field(skills.Single(s => (string)field(s, "Id") == "legacy"), "Category") == "",
                "Legacy flat skills are no longer supported.");
            return 5;
        }
        finally { Directory.Delete(directory, true); }
    }

    private static int TestChatResults()
    {
        var session = new AI.Assistant.Controls.ViewModels.SessionViewModel("test", "Result");
        session.ResetRun();
        session.AddUserMessage("Move R1");
        session.BeginReasoning();
        session.ShowPlan("Inspect, move, verify");
        session.Reasoning.IsExpanded = true;
        session.AddStep("move R1");
        session.AppendAnswer("I will inspect the board. ");
        session.FlushChunk();
        session.AppendAnswer("Still working.");
        session.SetFinalAnswer("R1 moved to (60, 50) mm; verified.");
        session.CompleteRun();
        session.FlushAll();
        var messages = session.GetDisplayMessages();
        Assert(messages.Count == 2 && messages[1].Text == "R1 moved to (60, 50) mm; verified.",
            "Final result retained progress text or unflushed streaming chunks.");
        Assert(!session.Items.Contains(session.Plan) && !session.Reasoning.IsExpanded &&
            !session.Reasoning.IsRunning && session.Reasoning.FullText.Contains("Inspect, move, verify"),
            "Completed plan/details did not collapse or the plan was lost.");
        session.ResetRun();
        session.AddUserMessage("Next request");
        session.AppendAnswer("Partial second response");
        session.SetRunError("Stopped.");
        session.CompleteRun();
        messages = session.GetDisplayMessages();
        Assert(messages.Count == 4 && messages[1].Text == "R1 moved to (60, 50) mm; verified." &&
            messages[3].Kind == "error" && messages[3].Text == "Stopped.",
            "Interrupted request kept a partial answer or changed an earlier result.");
        var restored = new AI.Assistant.Controls.ViewModels.SessionViewModel("restored", "Result");
        restored.RestoreMessages(messages);
        Assert(restored.GetDisplayMessages().Count == 4, "Compacted display did not survive session restore.");
        string kind, text;
        AI.Assistant.Controls.AgentOutput.Parse(AI.Assistant.Controls.AgentOutput.Final + "Result", out kind, out text);
        Assert(kind == AI.Assistant.Controls.AgentOutput.Final && text == "Result", "Final result event was not parsed.");
        return 5;
    }

    private static int TestSymbolLayout()
    {
        var type = typeof(AltiumHelper).Assembly.GetType("AI.Assistant.SchematicSymbolLayout");
        var method = type.GetMethod("Create", BindingFlags.NonPublic | BindingFlags.Static);
        Func<string, string, string, Dictionary<string, object>> pin = (number, name, side) =>
            new Dictionary<string, object> { { "designator", number }, { "name", name }, { "side", side }, { "electrical", "passive" } };
        Func<object, string, object> field = (item, name) => item.GetType().GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).GetValue(item);
        Func<List<object>, string, string, object> create = (pins, name, designator) => method.Invoke(null, new object[] { pins, name, designator });
        var resistor = create(new List<object> { pin("1", "", ""), pin("2", "", "") }, "Resistor", "R?");
        var resistorPins = ((System.Collections.IEnumerable)field(resistor, "Pins")).Cast<object>().ToList();
        Assert((string)field(resistor, "Shape") == "resistor" && resistorPins.Count == 2, "Resistor template not selected.");
        Assert((double)field(resistorPins[0], "Y") == 0 && (double)field(resistorPins[1], "Y") == 0 &&
            (double)field(resistorPins[0], "X") + (double)field(resistorPins[0], "Length") == (double)field(resistor, "Left") &&
            (double)field(resistorPins[1], "X") - (double)field(resistorPins[1], "Length") == (double)field(resistor, "Right") &&
            (int)field(resistorPins[0], "Orientation") == 0 && (int)field(resistorPins[1], "Orientation") == 2,
            "Resistor pins do not meet the middle of the body with opposing orientations.");
        var capacitor = create(new List<object> { pin("1", "", "left"), pin("2", "", "right") }, "CAP", "C?");
        Assert((string)field(capacitor, "Shape") == "capacitor", "Nonpolarized capacitor template not selected.");
        var parts = new List<object> { pin("1", "IN", "left"), pin("2", "OUT", "right"), pin("3", "VCC", "top"), pin("4", "GND", "bottom") };
        var ic = create(parts, "Amplifier", "U?");
        foreach (object p in ((System.Collections.IEnumerable)field(ic, "Pins")))
        {
            double x = (double)field(p, "X"), y = (double)field(p, "Y"), len = (double)field(p, "Length");
            string side = (string)field(p, "Side");
            Assert(Math.Abs(x / 2.54 - Math.Round(x / 2.54)) < 0.00001 && Math.Abs(y / 2.54 - Math.Round(y / 2.54)) < 0.00001,
                "IC pin endpoint is off the schematic grid.");
            if (side == "left" || side == "right") Assert(y > (double)field(ic, "Bottom") && y < (double)field(ic, "Top") &&
                Math.Abs((side == "left" ? x + len : x - len) - (double)field(ic, side == "left" ? "Left" : "Right")) < 0.00001, "IC horizontal pin misses body edge.");
            else Assert(x > (double)field(ic, "Left") && x < (double)field(ic, "Right") &&
                Math.Abs((side == "top" ? y - len : y + len) - (double)field(ic, side == "top" ? "Top" : "Bottom")) < 0.00001, "IC vertical pin misses body edge.");
        }
        bool rejected = false;
        try { create(new List<object> { pin("1", "", "left"), pin("1", "", "right") }, "R", "R?"); }
        catch (TargetInvocationException ex) { rejected = ex.InnerException is ArgumentException; }
        Assert(rejected, "Duplicate pin numbers were accepted.");
        rejected = false;
        try { create(new List<object> { pin("1", "", "left"), pin("2", "", "left") }, "R", "R?"); }
        catch (TargetInvocationException ex) { rejected = ex.InnerException is ArgumentException; }
        Assert(rejected, "Invalid resistor pin sides were accepted.");
        return 14;
    }

    private static int TestProjectPaths()
    {
        string directory = Path.Combine(Path.GetTempPath(), "AI Assistant Path Tests");
        string project = Path.Combine(directory, "Board.PrjPcb");
        var resolve = typeof(AltiumHelper).GetMethod("ResolveDocumentPath", BindingFlags.NonPublic | BindingFlags.Static);
        Func<string, string, string> path = (value, kind) => (string)resolve.Invoke(null, new object[] { value, kind, project, Path.GetTempPath() });
        Assert(path("Sheets/Power", "SCH") == Path.Combine(directory, "Sheets", "Power.SchDoc"), "Relative schematic path escaped the project folder or extension was lost.");
        Assert(path("", "PCB") == Path.Combine(directory, "PCB1.PcbDoc"), "Default PCB path does not use the project folder.");
        Assert(path(Path.Combine(directory, "Lib", "Parts.SchLib"), "SCHLIB") == Path.Combine(directory, "Lib", "Parts.SchLib"), "Explicit library path changed.");
        bool rejected = false;
        try { path("Board.SchDoc", "PCB"); } catch (TargetInvocationException ex) { rejected = ex.InnerException is ArgumentException; }
        Assert(rejected, "Mismatched document extension was accepted.");
        rejected = false;
        try { path(@"C:Board.PcbDoc", "PCB"); } catch (TargetInvocationException ex) { rejected = ex.InnerException is ArgumentException; }
        Assert(rejected, "Drive-relative path was accepted.");
        rejected = false;
        try { path(@"..\Other\Power.SchDoc", "SCH"); } catch (TargetInvocationException ex) { rejected = ex.InnerException is ArgumentException; }
        Assert(rejected, "Relative document path escaped the project folder.");
        var reference = typeof(AltiumHelper).GetMethod("MakeSheetReference", BindingFlags.NonPublic | BindingFlags.Static);
        string parent = Path.Combine(directory, "Root.SchDoc");
        string child = Path.Combine(directory, "Sheets", "Power.SchDoc");
        Assert((string)reference.Invoke(null, new object[] { parent, child }) == Path.Combine("Sheets", "Power.SchDoc"), "Child-sheet subfolder reference was lost.");
        Assert((string)reference.Invoke(null, new object[] { child, parent }) == Path.Combine("..", "Root.SchDoc"), "Parent-relative sheet reference was lost.");
        string other = @"Z:\Other\Power.SchDoc";
        if (!string.Equals(Path.GetPathRoot(parent), Path.GetPathRoot(other), StringComparison.OrdinalIgnoreCase))
            Assert((string)reference.Invoke(null, new object[] { parent, other }) == other, "Cross-drive sheet reference was made relative.");
        return 9;
    }

    public static int Run()
    {
        int checks = 0;
        var buildUserPrompt = typeof(AgentEngine).GetMethod("BuildUserPrompt", BindingFlags.NonPublic | BindingFlags.Static);
        foreach (string request in new[] {
            "create me any symbol and footprint for stm32f103c8t6",
            "Inspect C:\\Libs\\\u041f\u043b\u0430\u0442\u0430.PcbLib",
            "\u0421\u043e\u0437\u0434\u0430\u0439 \u0444\u0443\u0442\u043f\u0440\u0438\u043d\u0442",
            "Erstelle einen Footprint" })
        {
            string actual = (string)buildUserPrompt.Invoke(null, new object[] { request });
            Assert(actual.StartsWith(request + "\n\n", StringComparison.Ordinal), "Language guidance changed the user's request.");
            Assert(actual.Contains("An English request requires English responses") &&
                actual.Contains("clarification questions") && actual.Contains("for every response") &&
                actual.Contains("Do not inherit the response language"), "Per-turn response language guidance is incomplete.");
            checks++;
        }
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
        checks += TestSkillDiscovery();
        checks += TestSymbolLayout();
        checks += TestProjectPaths();
        checks += TestChatResults();
        foreach (string name in new[] { ".", "..", @"..\outside", @"folder\child", @"C:\outside", "file:stream" })
        {
            var resolved = typeof(DesignCheckpoint).GetMethod("ResolveCheckpointDir", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { name });
            Assert(resolved == null, "Checkpoint name escaped the checkpoint directory: " + name);
            checks++;
        }
        return checks;
    }
}
