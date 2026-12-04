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
    private sealed class CallbackSdkProxy : RealProxy
    {
        private readonly Func<IMethodCallMessage, object> _handler;
        public CallbackSdkProxy(Type type, Func<IMethodCallMessage, object> handler) : base(type) { _handler = handler; }
        public override IMessage Invoke(IMessage message)
        {
            var call = (IMethodCallMessage)message;
            try
            {
                object result = _handler(call);
                var returnType = ((MethodInfo)call.MethodBase).ReturnType;
                if (result == null && returnType.IsValueType && returnType != typeof(void)) result = Activator.CreateInstance(returnType);
                return new ReturnMessage(result, call.Args, call.ArgCount, call.LogicalCallContext, call);
            }
            catch (Exception ex) { return new ReturnMessage(ex, call); }
        }
    }

    private static int TestFootprintReadback()
    {
        var placeholder = new CallbackSdkProxy(typeof(PCB.IPCB_LibComponent), c =>
            c.MethodName == "GetState_Pattern" ? "PCBComponent_1" : null).GetTransparentProxy();
        var target = new CallbackSdkProxy(typeof(PCB.IPCB_LibComponent), c =>
            c.MethodName == "GetState_Pattern" ? "STM32H743VI_LQFP100" : null).GetTransparentProxy();
        var pad = new CallbackSdkProxy(typeof(PCB.IPCB_Pad), c => null).GetTransparentProxy();
        string selected = "STM32H743VI_LQFP100";
        int position = 0;
        bool brokenIterator = false;
        bool ignoreSelection = false;
        int destroyed = 0;
        var sdkCalls = new List<string>();
        var iterator = new CallbackSdkProxy(typeof(PCB.IPCB_BoardIterator), c =>
        {
            sdkCalls.Add("iterator." + c.MethodName);
            if (c.MethodName == "FirstPCBObject" || c.MethodName == "Internal_FirstPCBObject") position = 0;
            else if (c.MethodName == "NextPCBObject" || c.MethodName == "Internal_NextPCBObject") position++;
            else return null;
            return selected == "STM32H743VI_LQFP100" && position < 100 ? pad : null;
        }).GetTransparentProxy();
        var board = new CallbackSdkProxy(typeof(PCB.IPCB_Board), c =>
        {
            sdkCalls.Add("board." + c.MethodName);
            if (c.MethodName == "BoardIterator_Create" || c.MethodName == "Internal_BoardIterator_Create") return brokenIterator ? null : iterator;
            if (c.MethodName == "BoardIterator_Destroy") destroyed++;
            return null;
        }).GetTransparentProxy();
        var library = new CallbackSdkProxy(typeof(PCB.IPCB_Library), c =>
        {
            switch (c.MethodName)
            {
                case "Internal_GetState_CurrentComponent": return selected == "PCBComponent_1" ? placeholder : target;
                case "ComponentCount": return 2;
                case "Internal_GetComponent": return (int)c.Args[0] == 0 ? placeholder : target;
                case "SetBoardToComponentByName": if (!ignoreSelection) selected = (string)c.Args[0]; return true;
                case "Internal_GetState_Board": return board;
                default: return null;
            }
        }).GetTransparentProxy();
        var rows = (List<Dictionary<string, object>>)Invoke("ReadLibraryFootprints", library);
        Assert(rows.Count == 2 && (int)rows[0]["PadCount"] == 0 && (int)rows[1]["PadCount"] == 100,
            "Footprint readback must count the selected library board, not empty component metadata: " + string.Join(", ", sdkCalls));
        Assert(selected == "STM32H743VI_LQFP100" && destroyed == 2, "Library inventory changed selection or leaked iterators.");
        brokenIterator = true;
        rows = (List<Dictionary<string, object>>)Invoke("ReadLibraryFootprints", library);
        Assert(rows.Exists(r => r.ContainsKey("error")) && !rows.Exists(r => r.ContainsKey("PadCount")),
            "Failed pad inspection was reported as zero pads.");
        Assert(selected == "STM32H743VI_LQFP100", "Failed library inspection did not restore the selected footprint.");
        brokenIterator = false;
        selected = "PCBComponent_1";
        var opened = (Dictionary<string, object>)Invoke("OpenFootprintInLibrary", library, "STM32H743VI_LQFP100");
        Assert(selected == "STM32H743VI_LQFP100" && (bool)opened["Selected"] && (int)opened["PadCount"] == 100,
            "Opening an existing footprint left the default placeholder selected.");
        selected = "PCBComponent_1";
        ignoreSelection = true;
        bool rejected = false;
        try { Invoke("OpenFootprintInLibrary", library, "STM32H743VI_LQFP100"); }
        catch (TargetInvocationException ex) { rejected = ex.InnerException is InvalidOperationException; }
        Assert(rejected, "An SDK success flag was accepted despite the wrong current footprint.");
        return 6;
    }

    private static int TestDefaultFootprintReuse()
    {
        string name = "PCBCOMPONENT_1";
        int components = 1;
        bool hasGeometry = false;
        bool inspectFailed = false;
        int destroyed = 0;
        var graphic = new CallbackSdkProxy(typeof(PCB.IPCB_Track), c => null).GetTransparentProxy();
        var iterator = new CallbackSdkProxy(typeof(PCB.IPCB_BoardIterator), c =>
            c.MethodName == "Internal_FirstPCBObject" && hasGeometry ? graphic : null).GetTransparentProxy();
        var board = new CallbackSdkProxy(typeof(PCB.IPCB_Board), c =>
        {
            if (c.MethodName == "Internal_BoardIterator_Create") return inspectFailed ? null : iterator;
            if (c.MethodName == "BoardIterator_Destroy") destroyed++;
            return null;
        }).GetTransparentProxy();
        var component = new CallbackSdkProxy(typeof(PCB.IPCB_LibComponent), c =>
        {
            if (c.MethodName == "GetState_Pattern") return name;
            if (c.MethodName == "SetState_Pattern") name = (string)c.Args[0];
            return null;
        }).GetTransparentProxy();
        var library = new CallbackSdkProxy(typeof(PCB.IPCB_Library), c =>
        {
            switch (c.MethodName)
            {
                case "ComponentCount": return components;
                case "Internal_GetComponent": return component;
                case "Internal_GetState_CurrentComponent": return component;
                case "SetBoardToComponentByName": return (string)c.Args[0] == name;
                case "Internal_GetState_Board": return board;
                default: throw new InvalidOperationException("Unexpected library mutation: " + c.MethodName);
            }
        }).GetTransparentProxy();
        Assert(Invoke("ReuseEmptyDefaultFootprint", library, "STM32_LQFP48") != null && name == "STM32_LQFP48" && destroyed == 1,
            "The empty default footprint must be renamed in place without adding or removing components.");
        name = "PCBCOMPONENT_1";
        hasGeometry = true;
        Assert(Invoke("ReuseEmptyDefaultFootprint", library, "NEW") == null && name == "PCBCOMPONENT_1",
            "A default-named footprint containing graphics was overwritten.");
        hasGeometry = false;
        name = "USER_PART";
        Assert(Invoke("ReuseEmptyDefaultFootprint", library, "NEW") == null && name == "USER_PART",
            "A user footprint was renamed.");
        name = "PCBCOMPONENT_1";
        components = 2;
        Assert(Invoke("ReuseEmptyDefaultFootprint", library, "NEW") == null, "A populated library was treated as a fresh library.");
        components = 1;
        inspectFailed = true;
        bool rejected = false;
        try { Invoke("ReuseEmptyDefaultFootprint", library, "NEW"); }
        catch (TargetInvocationException ex) { rejected = ex.InnerException is InvalidOperationException; }
        Assert(rejected && name == "PCBCOMPONENT_1", "Failed geometry inspection allowed renaming.");
        return 5;
    }

    private static int TestEmptyNamedFootprintRecovery()
    {
        bool boardGeometry = false, storedGeometry = false, brokenBoard = false, brokenComponent = false;
        int destroyedBoard = 0, destroyedComponent = 0;
        var graphic = new CallbackSdkProxy(typeof(PCB.IPCB_Track), c => null).GetTransparentProxy();
        var boardIterator = new CallbackSdkProxy(typeof(PCB.IPCB_BoardIterator), c =>
            c.MethodName == "Internal_FirstPCBObject" && boardGeometry ? graphic : null).GetTransparentProxy();
        var groupIterator = new CallbackSdkProxy(typeof(PCB.IPCB_GroupIterator), c =>
            c.MethodName == "Internal_FirstPCBObject" && storedGeometry ? graphic : null).GetTransparentProxy();
        var component = new CallbackSdkProxy(typeof(PCB.IPCB_LibComponent), c =>
        {
            switch (c.MethodName)
            {
                case "GetState_Pattern": return "STM32F103C8T6_LQFP48";
                case "Internal_GroupIterator_Create": return brokenComponent ? null : groupIterator;
                case "GroupIterator_Destroy": destroyedComponent++; return null;
                default: throw new InvalidOperationException("Unexpected component mutation: " + c.MethodName);
            }
        }).GetTransparentProxy();
        var board = new CallbackSdkProxy(typeof(PCB.IPCB_Board), c =>
        {
            if (c.MethodName == "Internal_BoardIterator_Create") return brokenBoard ? null : boardIterator;
            if (c.MethodName == "BoardIterator_Destroy") { destroyedBoard++; return null; }
            throw new InvalidOperationException("Unexpected board mutation: " + c.MethodName);
        }).GetTransparentProxy();
        var library = new CallbackSdkProxy(typeof(PCB.IPCB_Library), c =>
        {
            switch (c.MethodName)
            {
                case "SetBoardToComponentByName": return (string)c.Args[0] == "STM32F103C8T6_LQFP48";
                case "Internal_GetState_CurrentComponent": return component;
                case "Internal_GetState_Board": return board;
                default: throw new InvalidOperationException("Unexpected library mutation: " + c.MethodName);
            }
        }).GetTransparentProxy();
        Assert((bool)Invoke("IsEmptyLibraryFootprint", library, component), "An empty named target cannot be resumed.");
        Assert(destroyedBoard == 1 && destroyedComponent == 1, "Footprint inspection leaked iterators.");
        boardGeometry = true;
        Assert(!(bool)Invoke("IsEmptyLibraryFootprint", library, component), "A footprint with board graphics was considered empty.");
        boardGeometry = false; storedGeometry = true;
        Assert(!(bool)Invoke("IsEmptyLibraryFootprint", library, component), "Stored component graphics were ignored.");
        storedGeometry = false; brokenBoard = true;
        bool rejected = false;
        try { Invoke("IsEmptyLibraryFootprint", library, component); }
        catch (TargetInvocationException ex) { rejected = ex.InnerException is InvalidOperationException; }
        Assert(rejected, "A failed board inspection allowed regeneration.");
        brokenBoard = false; brokenComponent = true;
        rejected = false;
        try { Invoke("IsEmptyLibraryFootprint", library, component); }
        catch (TargetInvocationException ex) { rejected = ex.InnerException is InvalidOperationException; }
        Assert(rejected, "A failed stored-geometry inspection allowed regeneration.");
        return 6;
    }

    private static int TestFootprintBoardCreation()
    {
        var editorPads = new List<PCB.IPCB_Pad>();
        int position = 0, destroyed = 0;
        bool dropLastPad = false;
        var iterator = new CallbackSdkProxy(typeof(PCB.IPCB_BoardIterator), c =>
        {
            if (c.MethodName == "Internal_FirstPCBObject") position = 0;
            else if (c.MethodName == "Internal_NextPCBObject") position++;
            else return null;
            return position < editorPads.Count ? editorPads[position] : null;
        }).GetTransparentProxy();
        var board = new CallbackSdkProxy(typeof(PCB.IPCB_Board), c =>
        {
            switch (c.MethodName)
            {
                case "AddPCBObject":
                    if (!dropLastPad || editorPads.Count < 47) editorPads.Add((PCB.IPCB_Pad)c.Args[0]);
                    return null;
                case "Internal_BoardIterator_Create": return iterator;
                case "BoardIterator_Destroy": destroyed++; return null;
                default: throw new InvalidOperationException("Unexpected board operation: " + c.MethodName);
            }
        }).GetTransparentProxy();
        var library = new CallbackSdkProxy(typeof(PCB.IPCB_Library), c =>
        {
            if (c.MethodName == "Internal_GetState_Board") return board;
            throw new InvalidOperationException("Creation must not switch components or transfer detached primitives: " + c.MethodName);
        }).GetTransparentProxy();
        string error;
        var specs = FootprintGenerator.Generate("LQFP48", new Dictionary<string, double> { { "pitch", 0.5 }, { "span", 9 } }, out error);
        Func<PadSpec, PCB.IPCB_Pad> create = spec => (PCB.IPCB_Pad)new CallbackSdkProxy(typeof(PCB.IPCB_Pad), c =>
            c.MethodName == "GetState_Name" ? spec.Name : null).GetTransparentProxy();
        Invoke("PopulateFootprintBoard", library, board, specs, false, create);
        Assert(editorPads.Count == 48 && editorPads[0].GetState_Name() == "1" && editorPads[47].GetState_Name() == "48",
            "Generated pads must be attached to the selected library editor board with their numbering intact.");
        Assert((int)Invoke("CountLibraryFootprintPads", library) == 48 && destroyed == 2,
            "Creation and readback disagree about the editor board or leak iterators.");
        editorPads.Clear(); dropLastPad = true;
        bool rejected = false;
        try { Invoke("PopulateFootprintBoard", library, board, specs, false, create); }
        catch (TargetInvocationException ex) { rejected = ex.InnerException is InvalidOperationException && ex.InnerException.Message.Contains("47 of 48"); }
        Assert(rejected, "Incomplete board registration must prevent successful creation and saving.");
        return 3;
    }

    private static int TestAgentTaskTools()
    {
        var select = typeof(AgentEngine).GetMethod("SelectTaskTools", BindingFlags.NonPublic | BindingFlags.Static);
        var all = MCPToolRegistry.GetAllTools().ToList();
        var selected = (List<MCPTool>)select.Invoke(null, new object[] { all, "create me anywhere symbol and footprint stm32f103c8t6 fast" });
        Assert(selected.Count < all.Count / 2 && selected.Any(t => t.Name == "sch_lib_add_symbol") &&
            selected.Any(t => t.Name == "pcb_lib_add_pads") && selected.Any(t => t.Name == "pdf_render_page"),
            "Library tasks must keep creation/evidence tools without sending the entire design catalog.");
        Assert(!selected.Any(t => t.Name == "pcb_route_net" || t.Name == "sch_place_component"),
            "Standalone library selection leaked unrelated design tools.");
        var mixed = (List<MCPTool>)select.Invoke(null, new object[] { all, "Create a symbol and place it on the board" });
        Assert(mixed.Count == all.Count, "Mixed library/design tasks lost required tools.");
        var independent = typeof(AgentEngine).GetMethod("IsIndependentRead", BindingFlags.NonPublic | BindingFlags.Static);
        Assert((bool)independent.Invoke(null, new object[] { "memory_read" }) &&
            !(bool)independent.Invoke(null, new object[] { "sch_lib_add_symbol" }),
            "An optional memory read must not cancel subsequent calls; failed mutations must stop dependent edits.");
        var hint = typeof(AgentEngine).GetMethod("AddLibraryNextStep", BindingFlags.NonPublic | BindingFlags.Static);
        Assert(((string)hint.Invoke(null, new object[] { "create_sch_library", "Created file", false })).Contains("sch_lib_add_symbol"),
            "File creation must identify the unfinished component population step.");
        Assert((string)hint.Invoke(null, new object[] { "create_sch_library", "Error: failed", true }) == "Error: failed",
            "A failed library creation was presented as a populated container.");
        return 6;
    }

    private static int TestCompactFootprintRows()
    {
        string json = "{\"rows\":[{\"first\":1,\"count\":12,\"x\":-4.25,\"y\":2.75,\"dy\":-0.5,\"size_x\":1.2,\"size_y\":0.3}," +
            "{\"first\":13,\"count\":12,\"x\":-2.75,\"y\":-4.25,\"dx\":0.5,\"size_x\":0.3,\"size_y\":1.2}," +
            "{\"first\":25,\"count\":12,\"x\":4.25,\"y\":-2.75,\"dy\":0.5,\"size_x\":1.2,\"size_y\":0.3}," +
            "{\"first\":37,\"count\":12,\"x\":2.75,\"y\":4.25,\"dx\":-0.5,\"size_x\":0.3,\"size_y\":1.2}]}";
        var pads = (List<PadSpec>)Invoke("ParseLibraryPads", json);
        Assert(pads.Count == 48 && pads.Select(p => p.Name).Distinct().Count() == 48, "Compact rows lost pin numbers.");
        Assert(pads[0].X == -4.25 && pads[0].Y == 2.75 && pads[11].Y == -2.75 &&
            pads[12].X == -2.75 && pads[23].X == 2.75 && pads[24].Y == -2.75 &&
            pads[35].Y == 2.75 && pads[36].X == 2.75 && pads[47].X == -2.75,
            "Compact expansion changed QFP top-view numbering or row direction.");
        Assert(pads[12].SizeX == 0.3 && pads[12].SizeY == 1.2 && pads[0].SizeX == 1.2,
            "Compact expansion changed pad orientation.");
        var raw = (List<PadSpec>)Invoke("ParseLibraryPads", "[{\"name\":\"A1\",\"x\":1,\"y\":2,\"size_x\":0.5,\"size_y\":0.6}]");
        Assert(raw.Count == 1 && raw[0].Name == "A1" && raw[0].X == 1, "Legacy raw pad arrays broke.");
        foreach (string invalid in new[] { "[]", "{\"rows\":[{\"count\":1.5}]}", "{\"rows\":[{\"count\":5000}]}",
            "{\"rows\":[{\"count\":1,\"size_x\":-1}]}" })
        {
            bool rejected = false;
            try { Invoke("ParseLibraryPads", invalid); }
            catch (TargetInvocationException ex) { rejected = ex.InnerException is ArgumentException; }
            Assert(rejected, "Invalid compact geometry was accepted before mutation.");
        }
        return 8;
    }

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
                "# Capture\ndescription: capture a circuit\ntopics: capture-alias\nrequires: legacy\ntools: sch_get_component");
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
            Assert(((List<string>)field(capture, "Tools")).Contains("sch_get_component"),
                "Tool requirements after dependency metadata were not parsed.");
            Assert((string)field(skills.Single(s => (string)field(s, "Id") == "route"), "Category") == "pcb/routing",
                "Nested category path was not normalized.");
            Assert((string)field(skills.Single(s => (string)field(s, "Id") == "legacy"), "Category") == "",
                "Legacy flat skills are no longer supported.");
            var readBundle = typeof(AgentSkills).GetMethod("ReadSkillBundle", BindingFlags.NonPublic | BindingFlags.Static);
            Func<string, string> read = names => (string)readBundle.Invoke(null, new object[] { scan.Invoke(null, new object[] { directory }), names });
            string bundle = read("capture, legacy");
            Assert(bundle.Contains("# Capture") && bundle.Contains("# Legacy") &&
                bundle.IndexOf("=== Skill: legacy ===") == bundle.LastIndexOf("=== Skill: legacy ==="),
                "Skill dependencies were omitted or duplicated.");
            File.AppendAllText(Path.Combine(directory, "legacy.md"), "\nrequires: capture");
            Assert(read("capture").Contains("# Legacy"), "A dependency cycle prevented bundle loading.");
            Assert(read("missing").StartsWith("Error:"), "An unknown skill was accepted.");
            File.AppendAllText(Path.Combine(directory, "legacy.md"), ", missing");
            Assert(read("capture").StartsWith("Error:"), "Missing dependency returned a partial workflow as success.");
            File.WriteAllText(Path.Combine(directory, "large.md"), "# Large\ndescription: large\n" + new string('x', 61000));
            Assert(read("large").StartsWith("Error:"), "Oversized bundles must not silently truncate workflow instructions.");
            Assert(AgentContext.FindPath() != null, "Packaged Altium context cannot be located.");
            return 12;
        }
        finally { Directory.Delete(directory, true); }
    }

    private static int TestPdfPageSearch()
    {
        string fixture = Path.Combine(Path.GetTempPath(), "AI.PdfOrder-" + Guid.NewGuid().ToString("N") + ".pdf");
        try
        {
            File.WriteAllText(fixture, "%PDF-1.4\n" +
                "1 0 obj << /Type /Catalog /Pages 2 0 R >> endobj\n" +
                "2 0 obj << /Type /Pages /Kids [5 0 R 3 0 R] /Count 2 >> endobj\n" +
                "3 0 obj << /Type /Page /Parent 2 0 R /Contents 4 0 R >> endobj\n" +
                "4 0 obj << /Length 34 >> stream\nBT (SECOND_PHYSICAL_PAGE) Tj ET\nendstream endobj\n" +
                "5 0 obj << /Type /Page /Parent 2 0 R /Contents 6 0 R >> endobj\n" +
                "6 0 obj << /Length 33 >> stream\nBT (FIRST_PHYSICAL_PAGE) Tj ET\nendstream endobj\n%%EOF");
            var extractor = typeof(AltiumHelper).Assembly.GetType("AI.Assistant.PdfTextExtractor");
            object[] args = { fixture, null, null };
            bool ok = (bool)extractor.GetMethod("TryExtract").Invoke(null, args);
            var extracted = args[1] as List<string>;
            Assert(ok && extracted.Count == 2 && extracted[0].Contains("FIRST_PHYSICAL_PAGE") &&
                extracted[1].Contains("SECOND_PHYSICAL_PAGE"), "PDF text must follow the page tree, not file object order: " + args[2]);
        }
        finally { File.Delete(fixture); }
        var pages = new List<string> {
            "Contents: Pin definitions ........ 25",
            null,
            "Printed page 25: LQFP48 pinout with package-specific numbering",
            "Printed page 99: LQFP48 mechanical drawing",
            "An unrelated BGA package"
        };
        string found = (string)Invoke("FindPdfText", pages, "lqfp48|not present", 12);
        Assert(found.Contains("=== PAGE 3 ===") && found.Contains("=== PAGE 4 ===") &&
            !found.Contains("=== PAGE 1 ===") && !found.Contains("=== PAGE 5 ==="),
            "PDF search must locate the selected package using physical pages and case-insensitive literal alternatives.");
        string capped = (string)Invoke("FindPdfText", pages, "LQFP48", 1);
        Assert(capped.Contains("=== PAGE 3 ===") && !capped.Contains("=== PAGE 4 ===") && capped.Contains("limit"),
            "PDF search did not honor the requested result limit.");
        Assert(((string)Invoke("FindPdfText", pages, "LQFP48", 0)).Contains("=== PAGE 3 ==="),
            "PDF search must clamp a nonpositive limit.");
        Assert(((string)Invoke("FindPdfText", pages, "missing", 12)).Contains("No text matches"),
            "PDF search must distinguish missing text from verified absence of a graphical pinout.");
        Assert(((string)Invoke("FindPdfText", pages, " | ", 12)).StartsWith("Error:"),
            "PDF search accepted empty alternatives.");
        Assert(MCPToolRegistry.GetTool("pdf_find_text").MaxResultChars >= 20000,
            "PDF search results would be truncated by the generic agent result cap.");
        return 7;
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
        var historySize = typeof(AgentEngine).GetMethod("SummarizableHistoryChars", BindingFlags.NonPublic | BindingFlags.Static);
        var history = new List<ChatMessage> { new ChatMessage { Role = "system", Content = new string('s', 100000) } };
        history.Add(new ChatMessage { Role = "user", Content = "Inspect PDF", Attachments = new List<ChatAttachment> {
            new ChatAttachment { Name = "page", FilePath = "missing-image.png", MediaType = "image/png" } } });
        for (int i = 0; i < 10; i++) history.Add(new ChatMessage { Role = "user", Content = new string('r', 5000) });
        Assert((long)historySize.Invoke(null, new object[] { history, 10 }) == "Inspect PDF".Length,
            "Base prompt, recent turns or image payload triggered history summarization.");
        history[1].Content = new string('o', 60000);
        Assert((long)historySize.Invoke(null, new object[] { history, 10 }) == 60000,
            "Large old text was excluded from history summarization.");
        checks += 2;
        foreach (var example in new Dictionary<string, int> {
            { "LQFP100", 100 }, { "LQFP48", 48 }, { "QFP-48", 48 }, { "TQFP64", 64 },
            { "SOIC8", 8 }, { "SOT23", 3 }, { "SOT23-5", 5 }, { "DIP16", 16 } })
        {
            string error;
            var pads = FootprintGenerator.Generate(example.Key, null, out error);
            Assert(error == null && pads != null && pads.Count == example.Value,
                "Package pin count was parsed incorrectly: " + example.Key);
            Assert(pads.Select(p => p.Name).Distinct().Count() == example.Value, "Package pad numbers are not unique.");
            checks++;
        }
        checks += TestFootprintReadback();
        checks += TestDefaultFootprintReuse();
        checks += TestEmptyNamedFootprintRecovery();
        checks += TestFootprintBoardCreation();
        checks += TestAgentTaskTools();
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
        checks += TestCompactFootprintRows();
        checks += TestSymbolLayout();
        checks += TestProjectPaths();
        checks += TestChatResults();
        checks += TestPdfPageSearch();
        foreach (string name in new[] { ".", "..", @"..\outside", @"folder\child", @"C:\outside", "file:stream" })
        {
            var resolved = typeof(DesignCheckpoint).GetMethod("ResolveCheckpointDir", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { name });
            Assert(resolved == null, "Checkpoint name escaped the checkpoint directory: " + name);
            checks++;
        }
        return checks;
    }
}
