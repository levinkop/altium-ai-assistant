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
AI.Assistant.csproj              Main project; builds + PostBuildEvent deploy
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
  MCPClient.cs                   MCPServer - async HTTP server (HttpListener, SSE, JSON-RPC 2.0)
  MCPSettings.cs                 Settings: port, autostart, log path, LLM defaults
  MCPTools.cs                    MCPTool model + MCPToolRegistry (tool catalog)
  ServerLog.cs                   Centralized file logging (MCP/LLM/SDK prefixes) + Catch helper

Shared\
  App.cs                         Composition root: owns MCPServer + AgentManager lifecycle
  MainThreadDispatcher.cs        Marshals SDK calls to Altium's main thread
  CapabilityProbe.cs             Detects Altium version/features at runtime
  ToolResult.cs                  Structured tool/op outcome (Ok + text or error)
  JsonUtil.cs                    JSON <-> CLR conversion helpers
  AgentFileLocator.cs            Resolves read-only agent files (skills, prompts, context)

Agent\
  AgentEngine.cs                 Agent loop: system prompt, tool calls, iteration limit
  AgentContext.cs                Loads altium_context.md (prompt injection + MCP resource)
  AgentProfiles.cs               AgentProfile model + AgentManager (profiles/sessions)
  AgentSettingsForm.cs           WPF dialog (XAML, runtime-loaded) to edit agent profiles
  CommandExecutor.cs             Entry command handler; everything goes to the agent
  LLMClient.cs                   OpenAI-compatible + Anthropic chat clients (function calling)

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
  AltiumHelper.Docs.cs           Offline docs cache: search/ask/crawl/status/prune
  AltiumHelper.Lib.cs            SchLib/PcbLib: list, add symbols/footprints, IPC-7351 generator
  AltiumHelper.PcbEdit.cs        PCB edits: primitives add/delete, select, repour, text
  AltiumHelper.PcbRead.cs        PCB reads: primitives, measurements, length report
  AltiumHelper.Route.cs          Manual routing: topology, route_net, fanout, diff-pair, cleanup
  AltiumHelper.Rules.cs          Design rules: list/get/set/add/delete, DRC, violations
  AltiumHelper.Sch.cs            Schematic: components, nets, ports, pins, power flags
  AltiumHelper.SchEdit.cs        Schematic edits: place component, wire, net label
  AltiumHelper.SchAudit.cs       Schematic audit: SchPinAudit (dup/unnamed pins)
  AltiumHelper.Qa.cs             Design QA: DesignHealthReport, component overlaps,
                                unrouted summary, BOM<->PCB alignment
  AltiumHelper.Web.cs            Web/PDF: web_fetch/search, datasheet fetch/pin-table/pin-parse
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

- **`Debug` / `Release`** (default): AD18+ variant. Builds against the vendored
  strong-named `SDK\` and outputs to `__out__\standalone\`.
- **`AD17`**: AD17 variant. Builds against the vendored unsigned `SDK\AD17\`,
  outputs to `__out__\ad17\`, and a `DeployAd17` target auto-detects AD17's
  per-instance folder(s) from the uninstall registry and copies the extension there.

```powershell
dotnet build "AI.Assistant.sln"           # AD18+ (Release)
dotnet build "AI.Assistant.sln" -c AD17   # AD17
```

- Target: **.NET Framework 4.8**, `AnyCPU` (the assembly is IL-only so it runs in the
  32-bit AD17 process and the 64-bit AD18+ processes; do NOT switch back to x64-only).
- Output: `__out__\standalone\` (AD18+) / `__out__\ad17\` (AD17).
- `PostBuildEvent` copies   `AI.Assistant.ins`, `AI.Assistant.rcs`, `AltiumContext.md`, `.config` and `Newtonsoft.Json.dll` into
  `$(ExtensionDeployDir)` (the extension folder of a specific Altium install).
- **Per-version builds are REQUIRED** - you cannot take one binary and drop it into every
  Altium install. AD17's `Altium.Dxp.*` assemblies are **unsigned**, while AD18+'s are
  **strong-named** (`PublicKeyToken=51600b9dd346ed18`). The CLR fusion binder will not bind
  a strong-named reference to an unsigned assembly nor a weak reference to a strong-named
  one, so a DLL built against one SDK fails to load in the other ("Could not load file or
  assembly ... Altium.Dxp.Interfaces ... PublicKeyToken=51600b9dd346ed18"). Always build
  against the SDK of the target version and deploy that build to that version's Extensions
  folder:
  - AD18+ (default): `Release` configuration - emits strong-named refs.
  - AD17: `AD17` configuration (in the VS configuration dropdown) - emits weak refs.
- **`AD17` configuration** is wired up entirely in MSBuild: `AltiumSDKPath` points to
  `SDK\AD17\`, `OutputPath` to `__out__\ad17\`, and the `DeployAd17` target resolves the
  AD17 instance folder(s) from the uninstall registry
  (`%ProgramData%\Altium\Altium Designer {GUID}\Extensions\AI.Assistant`) and deploys
  there automatically. The AD17 SDK assemblies are vendored in `SDK\AD17\`, so the build
  works without referencing the AD17 System folder directly.
- **Do NOT deploy the AD17 build to the shared `%APPDATA%\Altium\Extensions\` folder** -
  every Altium version scans that classic location, so an unsigned-ref AD17 binary would
  break the AD18+ installs. Use AD17's own instance folder under `%ProgramData%\Altium\`.
- **Multi-version deploy**: the `Release` and `AD17` configurations deploy to their own
  folders. Close ALL Altium Designer instances before building/deploying - a running
  instance locks the plugin DLL and the copy will fail.
- **Important:** `Altium.SDK.dll` is a build-time reference only (`Private=False`) and
  is NOT copied to the output or extension folders. At runtime Altium loads its own
  SDK assemblies from the Altium installation directory.
- After a build **restart Altium Designer** - the running process locks the DLL and the
  new one will not be picked up.

## Version compatibility (universal plugin)

- The plugin is intentionally **version-neutral**. It references only `Altium.SDK.Interfaces`,
  `Altium.Dxp.Classes` and `Altium.Dxp.Interfaces` from `$(AltiumSDKPath)` - all present in
  every Altium version. It does **NOT** reference `Altium.Edp.*` (AD21+ only) or `Altium.SDK`.
- Because AD17 is a 32-bit process and AD18+ are 64-bit, the assembly must be `AnyCPU`.
- `Altium.SDK.Interfaces` is strong-named with the SAME token in every version, so references
  to it are truly version-neutral. `Altium.Dxp.*` differ (unsigned in AD17, strong-named in
  AD18+) - this is why the compiled binary is per-version even though the source is shared.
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

- Transport: HTTP + Server-Sent Events (SSE) on `http://localhost:<port>/`
  - `GET /sse` - client connects and receives the `endpoint` event pointing to `/messages`
  - `GET /` - same handshake plus a legacy `hello` event for old clients
  - `POST /messages` (or `/sse`, `/messages`) - JSON-RPC 2.0 requests
    (`initialize`, `tools/list`, `tools/call`, `resources/list`, `resources/read`, ...)
  - `GET /health` - status
- Tools are registered in `MCPToolRegistry` (`Server\MCPTools.cs`).
  - `sdk_invoke` is registered manually (calls `SdkInvoker.Run`).
  - All other tools are auto-generated from `AltiumHelper` public static methods
    by `SdkToolGenerator` (snake_case names, JSON schemas, per-domain categories).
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
  system_prompt.md, altium_context.md) is loaded from the plugin folder via
  `AgentFileLocator`. Log file: `MyDocuments\AltiumMCP\ai_assistant.log` via `ServerLog`.
- No Cyrillic in the repository (all source/docs are English).
