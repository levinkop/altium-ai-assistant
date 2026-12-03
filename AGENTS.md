# AGENTS.md

## Project

**AI Assistant** is an MCP (Model Context Protocol) server plugin for Altium Designer
(any version). The plugin is implemented as an Altium panel (C#/.NET):

- Registers through the `AI.Assistant.ins` file (`PanelInfo` section).
- Shows a WPF UI in the Claude Code / OpenCode style with a command line.
- Runs an HTTP MCP server (JSON-RPC 2.0 + SSE) at `http://localhost:9100/`.
- Provides tools to work with PCB/SCH through the `Altium.SDK` API and drives an
  LLM "agent" that can autonomously inspect and modify a design.

The whole plugin lives in a single solution: **`AI.Assistant.sln`** with one project:

| Project | Assembly | Purpose |
|---|---|---|
| `AI.Assistant` (root project) | `AI.Assistant.dll` | Panel, MCP server, Altium wrappers, agent/LLM layer, WPF chat UI (all in one assembly) |

The WPF chat control (`AIAssistantControl`) follows **MVVM without code-behind**.
The view is a single `AIAssistantControl.xaml` (embedded resource, loaded at runtime
via `XamlReader` - no BAML/markup-compile, so plain `dotnet build` works). All logic
lives in view models (`AI.Assistant.Controls.ViewModels`) and all interaction is wired
through data bindings, commands, DataTemplates and attached behaviors
(`AI.Assistant.Controls.Behaviors`). The control's code-behind only loads the XAML and
sets the `DataContext`; there are no event handlers or UI-building statements left in it.

## Solution layout

```
AI.Assistant.sln                 Solution file (single solution, no spaces)
AI.Assistant.csproj              Main project; builds + opt-in DeployToAltium target
AGENTS.md                        This file
AltiumContext.md                 Domain context injected into the agent system prompt
App.config                       Port, autostart, LLM defaults, binding redirects
packages.config                  Newtonsoft.Json 13.0.3

Main\
  Main.cs                        Altium plugin entry point. IPluginFactory/PluginFactory
                                 MUST be in namespace CSharpPlugin. AIAssistantServerModule
                                 (namespace AI.Assistant) registers the panel.

Panel\
  MCPanel.cs                     MCPanel : ServerPanelView, IDisposable (panel registration)
  MCPanelForm.cs                 ServerPanelForm hosting the WPF control via ElementHost
  Commands.cs                    Static access to the panel instance (Commands.Panel)

Server\
  MCPClient.cs                   MCPServer - async HTTP server (HttpListener, SSE, JSON-RPC 2.0,
                                 Streamable HTTP, subscriptions/listen, MRTR elicitation,
                                 progress/logging notifications, roots/completion)
  McpProtocol.cs                 Protocol constants/negotiation, _meta keys, reserved error codes,
                                 capabilities, request-state HMAC (2026-07-28 + legacy revisions)
  McpTasks.cs                    Tasks extension (io.modelcontextprotocol/tasks): task model +
                                 manager (start/get/cancel/update/prune)
  MCPSettings.cs                 Settings: port, bind host, auth token, approval mode, log level,
                                 protocol version, server identity
  MCPTools.cs                    MCPTool model + MCPToolRegistry (tool catalog, async handlers,
                                 title/outputSchema/structuredContent, approval + task flags)
  ServerLog.cs                   Centralized file logging (MCP/LLM/SDK prefixes) + Catch helper +
                                 broadcast hook for the MCP logging capability

Shared\
  App.cs                         Composition root: owns MCPServer + AgentManager lifecycle
  MainThreadDispatcher.cs        Marshals SDK calls to Altium's main thread
  CapabilityProbe.cs             Detects Altium version/features at runtime
  ToolResult.cs                  Structured tool/op outcome (Ok + text or error)
  JsonUtil.cs                    JSON <-> CLR conversion helpers
  AgentFileLocator.cs            Resolves read-only agent files (skills, prompts, context)
  ApprovalBroker.cs              Destructive-tool approval gate (MCPApprovalMode off/ask/always-deny)
  DesignCheckpoint.cs            Project snapshots: checkpoint create/list/restore/delete, prune

Agent\
  AgentEngine.cs                 Agent loop: system prompt, tool calls, iteration limit
  AgentContext.cs                Loads altium_context.md (prompt injection + MCP resource)
  AgentProfiles.cs               AgentProfile model + AgentManager (profiles/sessions)
  AgentSettingsForm.cs           WPF dialog (XAML, runtime-loaded) to edit agent profiles
  ApiKeysForm.cs                 "Connect API keys" dialog (provider catalog, keys + Google OAuth)
  GoogleOAuth.cs                 Google OAuth 2.0 flow: consent URL, loopback listener, token
                                 exchange, refresh (used by "Sign in with Google")
  GoogleOAuthForm.cs             WPF "Sign in with Google" dialog (Client ID/Secret + browser flow)
  CommandExecutor.cs             Entry command handler; everything goes to the agent
  LLMClient.cs                   OpenAI-compatible + Anthropic chat clients (function calling);
                                 resolves OAuth bearer tokens (auto-refresh) for signed-in providers

Altium\
  AltiumHelper.cs                PUBLIC FACADE over Altium.SDK. All public static methods
                                with simple params are auto-registered as MCP tools.
  AltiumHelper.Project.cs        Project queries: summary, documents, sheet counts
  AltiumHelper.Documents.cs      Opening/focusing documents
  AltiumHelper.Pcb.cs            PCB: board info, components, nets, layers, select, zoom
  AltiumHelper.Ui.cs             UI commands (RunCommand), message dialogs
  AltiumHelper.Bom.cs            BOM: extract/group/validate, JSON+CSV export, BomCompare
  AltiumHelper.CmpDb.cs          Component DB (.DbLib/.SVNDbLib): tables, query, schema,
                                add/update/delete (OleDb)
  AltiumHelper.Compile.cs        Project compile + violations
  AltiumHelper.Check.cs          Engineering checks: silkscreen-vs-pad, rule coverage,
                                 net length vs target, design report export
  AltiumHelper.Checkpoint.cs     Checkpoint tools (create/list/restore/delete snapshots)
  AltiumHelper.Docs.cs           Offline docs cache: search/ask/crawl/status/prune
  AltiumHelper.Lib.cs            SchLib/PcbLib: list, add symbols/footprints, IPC-7351 generator
  AltiumHelper.PcbEdit.cs        PCB edits: primitives add/delete, select, repour, text
  AltiumHelper.Placement.cs      Placement: batch/absolute/relative component placement,
                                 selected components, component pins (dx/dy), net airline
                                 (MST) connectivity, placement + orientation verification
  AltiumHelper.Layers.cs         Layer visibility read/set, net class create/extend
  AltiumHelper.Capture.cs        Altium main-window screenshot (PNG -> DataDir\screenshots)
  AltiumHelper.Design.cs         End-to-end workflow: board outline, net creation,
                                 silkscreen text, schematic annotation, schematic->PCB import
  AltiumHelper.PcbRead.cs        PCB reads: primitives, measurements, length report
  AltiumHelper.Route.cs          Manual routing: topology, route_net, fanout, diff-pair, cleanup
  AltiumHelper.Rules.cs          Design rules: list/get/set/add/delete, DRC, violations
  AltiumHelper.Sch.cs            Schematic: components, nets, ports, pins, power flags
  AltiumHelper.SchEdit.cs        Schematic edits: place component, wire, net label, power port,
                                 port, junction (single calls + ECO ops)
  AltiumHelper.SchObjects.cs     Schematic objects: delete/update wires & labels, text, buses,
                                 bus entries, sheet symbols/entries (hierarchy), No-ERC,
                                 compile masks, parameter-set directives, footprint models
  AltiumHelper.SchAudit.cs       Schematic audit: SchPinAudit (dup/unnamed pins)
  AltiumHelper.Qa.cs             Design QA: DesignHealthReport, component overlaps,
                                unrouted summary, BOM<->PCB alignment
  AltiumHelper.Web.cs            Web/PDF: web_fetch/search, datasheet fetch/pin-table/pin-parse
  AltiumHelper.PcbObjects.cs     PCB primitives/objects: arc, fill, region, board cutout,
                                 keepout, pad, dimension, teardrops, selection/delete/move,
                                 component delete, place footprint from a library
  AltiumHelper.PcbStack.cs       Layer stack: detailed read, add/remove layers, copper/dielectric
                                 properties, plane nets, layer pairs, stack style
  AltiumHelper.PcbClasses.cs     Object classes (net/component/diff pairs) + generic rule
                                 creation for every TRuleKind, rule inspection/export
  AltiumHelper.LibEdit.cs        Library graphics: silk/courtyard/RefDes, footprint graphics,
                                 extruded/STEP 3D bodies, symbol graphics, delete symbol/footprint
  AltiumHelper.Variants.cs       Assembly variants: create/list/select/delete, DNP/alternate
                                 component variations, variant-aware BOM
  AltiumHelper.Outputs.cs        Project docs/parameters, save-all/close, STEP export,
                                 output jobs (Gerber, NC drill, ODB++, IPC-2581, pick&place,
                                 test points, PDF, netlist, BOM) and one-call fab export
  PdfTextExtractor.cs            Dependency-free PDF text parser (built-in fallback for
                                pdf_read and the datasheet tools; no external DLL needed)
  AltiumDocs.cs                  Offline Altium documentation cache + web search
  SdkInvoker.cs                  Reflection-based generic Altium.SDK caller (sdk_invoke tool)
  SdkToolGenerator.cs            Auto-registers AltiumHelper methods as MCP tools with schemas
  SdkToolHints.cs                Tool descriptions used by SdkToolGenerator

UI\
  AIAssistantControl.xaml          MVVM view: layout, resources, DataTemplates (messages,
                                   steps, reasoning/plan sections, tabs) and commands
                                   (embedded, parsed at runtime via XamlReader)
  AIAssistantControl.cs            Thin view code-behind: loads XAML, creates the view model,
                                   sets DataContext, exposes Log() to the host
  ViewModels\
    ViewModelBase.cs               INotifyPropertyChanged base + RelayCommand
    AIAssistantViewModel.cs        Root VM: sessions, commands, agent menu, timers
                                   (spinner/placeholder/stream), agent execution loop
    SessionViewModel.cs            Per-session VM: output items, streaming answer, history
    Items.cs                       MessageItem / StepItem / ReasoningSection / PlanSection /
                                   AgentMenuItem models
  Behaviors\
    Behaviors.cs                   Attached behaviors + converters: Markdown rendering,
                                   AutoScroll, Focus, ContextMenu open, Copy context menu,
                                   EmptyToVisibilityConverter
  AgentProviderSource.cs           Agent/session source interfaces + AgentOutput line protocol
```

## Build and deploy

Build **only** through Visual Studio (or `dotnet build "AI.Assistant.sln"` - same
MSBuild project). There is no standalone build script; everything is driven by
solution configurations in the `.sln`/`.csproj`:

- **Before the first build**, fetch the Altium SDK (proprietary, not committed):

  ```powershell
  powershell -ExecutionPolicy Bypass -File tools\Get-AltiumSDK.ps1
  ```

  The script copies the unsigned AD17 SDK assemblies (`Altium.SDK.Interfaces.dll`,
  `Altium.Dxp.Classes.dll`, `Altium.Dxp.Interfaces.dll`) from a local Altium
  installation into `SDK\AD17\`. Files in `SDK\` are git-ignored.
- **`Debug` / `Release`**: single universal build. The default `AltiumSDKPath`
  points to the fetched unsigned `SDK\AD17\`, which emits **weak references**.
  The CLR fusion binder binds a weak reference to a strong-named assembly too, so
  ONE binary loads in EVERY Altium version (unsigned AD17 and strong-named AD18+).
  Note: this weak->strong binding only works while the strong-named `Altium.Dxp.*`
  is **already loaded** in the AppDomain. AD18..AD23 load it early, but AD24+ do not,
  so the plugin ships an `AppDomain.AssemblyResolve` handler (`Shared\AssemblyResolver.cs`,
  installed from the `PluginFactory` static constructor) that loads the SDK assemblies
  from the Altium `System` directory on demand. Without it AD24+ fails at startup with
  `FileNotFoundException: Altium.Dxp.Interfaces, Version=1.0.0.0, ... PublicKeyToken=null`.
- Output: standard `bin\$(Configuration)\` (`bin\Debug\`, `bin\Release\`). This IS
  the deployment package - `AI.Assistant.ins`, `AI.Assistant.rcs`, `AltiumContext.md`,
  `system_prompt.md`, `.config`, `Newtonsoft.Json.dll` and `Skills\*.md` are copied
  there via `CopyToOutputDirectory`. Copy the whole `bin\Release\` folder into the
  target Altium's Extensions folder (e.g. `%ProgramData%\Altium\...\Extensions\AI.Assistant`
  or the shared `%APPDATA%\Altium\Extensions\AI.Assistant`).

```powershell
dotnet build "AI.Assistant.sln"           # build plugin and Releases installer
```

- Target: **.NET Framework 4.8**, `AnyCPU` (the assembly is IL-only so it runs in the
  32-bit AD17 process and the 64-bit AD18+ processes; do NOT switch back to x64-only).
- Output: `bin\$(Configuration)\` - the extension is fully self-contained there.
- **The universal build is possible because** AD17's `Altium.Dxp.*` assemblies are
  **unsigned**, while AD18+'s are **strong-named** (`PublicKeyToken=51600b9dd346ed18`).
  Compiling against the unsigned SDK emits weak references, and the fusion binder
  binds a weak reference to the matching strong-named assembly as well. The reverse
  is NOT true: a DLL built against the strong-named SDK emits a strong-named reference
  that will not bind to AD17's unsigned assemblies. Hence we always build against
  `SDK\AD17\` and never against the strong-named SDK.
- **Important:** `Altium.SDK.dll` is a build-time reference only (`Private=False`) and
  is NOT copied to the output or extension folders. At runtime Altium loads its own
  SDK assemblies from the Altium installation directory.
- Deploy hook (opt-in): the `DeployToAltium` target runs only when
  `AltiumExtensionsDir` is passed, e.g.
  `dotnet build AI.Assistant.sln /p:AltiumExtensionsDir="%APPDATA%\Altium\Extensions\AI.Assistant"`
  or `.\build.ps1 -DeployTo "..."`. A plain build creates `Releases\AI.Assistant.Setup.<version>.exe` via
  `tools\Build-Installer.ps1` and `Install\Setup.cs`, without elevation or local
  installation. Pass `-p:BuildInstaller=false` to skip packaging. Local installation
  is opt-in via `install-all.bat` or `-p:InstallAllAltium=true` (requires elevation).
- Close ALL Altium Designer instances before copying the extension into an install -
  a running instance locks the plugin DLL and the copy will fail. After a deploy
  **restart Altium Designer** - the running process locks the DLL and the new one will
  not be picked up.

## Version compatibility (universal plugin)

- The plugin is intentionally **version-neutral**. It references only `Altium.SDK.Interfaces`,
  `Altium.Dxp.Classes` and `Altium.Dxp.Interfaces` from `$(AltiumSDKPath)` - all present in
  every Altium version. It does **NOT** reference `Altium.Edp.*` (AD21+ only) or `Altium.SDK`.
- Because AD17 is a 32-bit process and AD18+ are 64-bit, the assembly must be `AnyCPU`.
- `Altium.SDK.Interfaces` is strong-named with the SAME token in every version, so references
  to it are truly version-neutral. `Altium.Dxp.*` differ (unsigned in AD17, strong-named in
  AD18+). Compiling against the **unsigned** `SDK\AD17\` emits weak references that bind to
  both the unsigned (AD17) and strong-named (AD18+) `Altium.Dxp.*`, so ONE build works in
  every Altium version. The reverse does not work: a strong-named reference will not bind to
  AD17's unsigned assemblies - which is why the AD17 SDK is the default build target.
- The weak->strong binding above only happens when the strong-named `Altium.Dxp.*` assembly
  is already loaded when the weak reference resolves. In AD18..AD23 Altium loads it during
  startup, so a plain weak reference binds. In AD24+ it is not loaded yet when the extension
  initializes, so the weak reference cannot be satisfied by probing and would raise
  `FileNotFoundException` - this is what the `AssemblyResolver` (`Shared\AssemblyResolver.cs`)
  prevents. It is installed from the **static constructor of `CSharpPlugin.PluginFactory`**
  (which runs before Altium resolves the `RT_ClientServerInterface.IClient` signature of
  `InvokePluginFactory`) and loads `Altium.Dxp.*`/`Altium.SDK.*` from the Altium `System`
  directory on demand. Do NOT move this installation into a module initializer: the .NET
  Framework CLR ignores module initializers, and the plugin targets .NET Framework 4.8.
- Schematic-library tools (`sch_lib_*`, `create_sch_library`, `place_schematic_component`,
  schematic component list/count/highlight) work through the version-neutral `SCH`/`ISch_*`
  object model in `Altium.SDK.Interfaces` (verified against the AD17 SDK) and are available in
  every Altium version. All `sch_lib_*`/`pcb_lib_*` tools accept an empty `libraryPath` to act
  on the currently open/focused library document; `get_open_library_info` reports the open
  library's name and path. Avoid `Rt_Schematic.*`, `rt_basic.*`, `RT_Workspace.*` and
  `Altium.Edp.*` unless you guard them per version.
- When adding new Altium code: use types from `PCB`/`SCH`/`EDP` namespaces that live in
  `Altium.SDK.Interfaces` (verify against the AD17 SDK - `-p:AltiumSDKPath=...AD17\System`).
  Avoid `Rt_Schematic.*`, `rt_basic.*`, `RT_Workspace.*` and `Altium.Edp.*` unless you
  guard them per version.

## Critical requirements (lessons from bugs)

1. **`IPluginFactory` and `PluginFactory` MUST be in `namespace CSharpPlugin`** -
   otherwise Altium cannot find the entry point and the panel will not appear.
2. **Do NOT reference `Altium.SDK.dll` directly.** Reference only the version-neutral SDK
   assemblies from `$(AltiumSDKPath)` that exist in every Altium version
   (`Altium.SDK.Interfaces`, `Altium.Dxp.*`; NOT `Altium.Edp.*`), all
   `SpecificVersion=False`, `Private=False`) so the built DLL has no binding to a specific
   `Altium.SDK` version. At runtime Altium loads its own SDK assemblies from its
   installation directory. Keep `SpecificVersion=False`.
3. **Verify the panel**: it appears under `View -> Panels -> PCB`/`Client`
   (category set in the `.ins`: `Category = '&Client'`).
4. The panel `Name` in the `.ins` (`PanelInfo.Name`) must match `PanelName`
   in the panel class (`MCPanel.PanelName = "MCPanel"`).
5. **Do not commit after every change** - only when explicitly asked by the user.

## How MCP works

- Protocols: revisions `2024-11-05`, `2025-03-26`, `2025-06-18`, `2025-11-25`
  and the newest, **`2026-07-28`** (offered first; older clients are served
  unchanged). Version negotiation/constants live in `Server\McpProtocol.cs`;
  the Tasks extension lives in `Server\McpTasks.cs`.
- Transport: HTTP + Server-Sent Events (SSE) on `http://localhost:<port>/`
  - `GET /sse` - client connects and receives the `endpoint` event pointing to `/messages`
  - `GET /` - same handshake plus a legacy `hello` event for old clients
  - `POST /mcp` - modern **Streamable HTTP** transport (session ids, response +
    notifications on one stream); `Accept: text/event-stream` selects it
  - `POST /messages` (or `/sse`, `/messages`) - JSON-RPC 2.0 requests
    (`initialize`, `server/discover`, `tools/list`, `tools/call`, `resources/list`,
    `resources/read`, `subscriptions/listen`, `tasks/get`, ...)
  - `GET /health` - status
- 2026-07-28 features: stateless `_meta` envelope (protocol version + client
  capabilities, no handshake needed), `server/discover`, mandatory `resultType`,
  `ttlMs`/`cacheScope` cache hints, `Mcp-Method`/`Mcp-Name`/`MCP-Protocol-Version`
  header validation (error `-32020`), MRTR `InputRequiredResult` (elicitation-based
  approval when the client declares the `elicitation` capability), and the Tasks
  extension (`io.modelcontextprotocol/tasks`). Gate every 2026-only behavior on the
  negotiated version so older clients are never affected.
- Tools are registered in `MCPToolRegistry` (`Server\MCPTools.cs`).
  - `sdk_invoke` is registered manually (calls `SdkInvoker.Run`).
  - All other tools are auto-generated from `AltiumHelper` public static methods
    by `SdkToolGenerator` (snake_case names, JSON schemas, per-domain categories;
    `tools/list` is sorted by name and tools carry `title`, optional
    `outputSchema`/`structuredContent` and a `RunAsTask` flag).
- Resources: `altium://context` exposes `AltiumContext.md` so MCP clients can read it.
- Altium access: `AltiumHelper` facade -> domain partial files -> `SdkInvoker` for
  arbitrary SDK calls. All SDK calls are marshalled to Altium's main thread.

## Adding a new MCP tool

1. Add a public static method to the right `AltiumHelper.*` partial file
   (parameters must be simple: string/number/bool/enum, at most 3).
2. Add a `Hints[m.Name]` description in `SdkToolGenerator.cs` (core hints)
   or `SdkToolHints.cs` (extended per-domain hints) so the tool has
   a good description for the LLM.
3. The tool name becomes the snake_case of the method name
   (e.g. `ShowPcbComponent` -> `show_pcb_component`).
4. Rebuild, restart Altium, check `tools/list` over the MCP endpoint.

For low-level/arbitrary SDK access, document the pattern in `sdk_invoke` and, when
useful, add a dedicated helper instead of raw navigation.

## Agent / LLM layer

- `CommandExecutor.ExecuteAsync` is the single entry point from the UI; any input
  (with or without an `ai:` prefix) is delegated to `AgentManager.RunAgentAsync`.
- `AgentEngine` builds the system prompt (rules + tool list + `AltiumContext.md`),
  runs up to 40 iterations of LLM->tool_calls->tool results, and streams lines via
  the `@@STEP@@`/`@@RESULT@@`/`@@ANSWER@@`/`@@ERROR@@` protocol to the WPF control.
- `LLMClient` supports OpenAI-compatible APIs and Anthropic. OpenAI-compatible
  providers stream tokens live (`ChatStreamAsync`), so the panel shows the first
  token fast and Stop cancels the in-flight request. Local servers (Ollama/LM
  Studio/llama.cpp) are auto-detected by the base URL.
- Agent profiles and sessions persist next to the plugin DLL
  (`agents.json`, `active_agent.txt`). Editing profiles is done via `AgentSettingsForm`.

## Conventions

- UI strings: English (Claude Code style).
- Code comments only where necessary; public API has XML doc comments.
- Namespace: `AI.Assistant` (plugin), `AI.Assistant.Controls` (WPF controls).
- Assembly: `AI.Assistant.dll`.
- All plugin state (agents.json, active_agent.txt, memory.md, docs/cache) lives in
  `MCPSettings.DataDir` = `MyDocuments\AltiumMCP\` in the user's profile. No files are
  ever created next to the plugin DLL or under ProgramData. Read-only content (skills,
  system_prompt.md, altium_context.md, concise_answers.md) is loaded from the plugin
  folder via `AgentFileLocator`. `concise_answers.md` holds strict response-style rules
  (super-laconic answers) and is appended to the agent system prompt by `AgentEngine`.
  Log file: `MyDocuments\AltiumMCP\ai_assistant.log` via `ServerLog`.
- No Cyrillic in the repository (all source/docs are English).
