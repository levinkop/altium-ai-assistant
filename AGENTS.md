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

The WPF chat control (`AIAssistantControl`) is a partial class in namespace
`AI.Assistant.Controls` split across several files (Theme / Sessions / Input /
Reasoning / Output / Agents). The static layout and all visual resources
(brushes, gradients, shadows, button templates, dark scrollbar) live in
`AIAssistantControl.xaml` (embedded resource, loaded at runtime via `XamlReader` -
no BAML/markup-compile, so plain `dotnet build` works); dynamic parts (tabs,
bubbles, reasoning, menus) are built in code-behind.

## Solution layout

```
AI.Assistant.sln                 Solution file (single solution, no spaces)
AI.Assistant.csproj              Main project; builds + PostBuildEvent deploy
AGENTS.md                        This file
AltiumContext.md                 Domain context injected into the agent system prompt
agents.json                      LLM provider profiles (copied to deploy dir)
App.config                       Port, autostart, LLM defaults, binding redirects
packages.config                  Newtonsoft.Json 13.0.3
SDK\Altium.SDK.dll               Altium .NET API reference (version must match installed Altium)

Main\
  Main.cs                        Altium plugin entry point. IPluginFactory/PluginFactory
                                 MUST be in namespace CSharpPlugin. AIAssistantServerModule
                                 (namespace AI.Assistant) registers the panel.

Panel\
  MCPanel.cs                     MCPanel : ServerPanelView, IDisposable (panel registration)
  MCPanelForm.cs                 ServerPanelForm hosting the WPF control via ElementHost
  Commands.cs                    Static access to the panel instance (Commands.Panel)

Server\
  MCPClient.cs                   MCPServer - HTTP server (HttpListener, SSE, JSON-RPC 2.0)
  MCPSettings.cs                 Settings: port, autostart, log path, LLM defaults
  MCPTools.cs                    MCPTool model + MCPToolRegistry (tool catalog)
  ServerLog.cs                   Centralized file logging (MCP/LLM/SDK prefixes)

Agent\
  AgentEngine.cs                 Agent loop: system prompt, tool calls, iteration limit
  AgentContext.cs                Loads altium_context.md (prompt injection + MCP resource)
  AgentProfiles.cs               AgentProfile model + AgentManager (profiles/sessions)
  AgentSettingsForm.cs           WinForms dialog to edit agent profiles
  CommandExecutor.cs             Entry command handler; everything goes to the agent
  LLMClient.cs                   OpenAI-compatible + Anthropic chat clients (function calling)

Altium\
  AltiumHelper.cs                PUBLIC FACADE over Altium.SDK. All public static methods
                                 with simple params are auto-registered as MCP tools.
  AltiumHelper.Project.cs        Project queries: summary, documents, sheet counts
  AltiumHelper.Documents.cs      Opening/focusing documents
  AltiumHelper.Pcb.cs            PCB: board info, components, nets, layers, select, zoom
  AltiumHelper.Schematic.cs      Schematic: components, highlight/show by designator
  AltiumHelper.Ui.cs             UI commands (RunCommand), message dialogs
  AltiumDocs.cs                  Offline Altium documentation cache + web search
  SdkInvoker.cs                  Reflection-based generic Altium.SDK caller (sdk_invoke tool)
  SdkToolGenerator.cs            Auto-registers AltiumHelper methods as MCP tools with schemas

UI\
  AIAssistantControl.xaml          Static layout + resources (embedded, parsed at runtime via XamlReader)
  AIAssistantControl.cs          WPF chat control (partial): core fields, ctor, LoadXaml, hero/chat views
  AIAssistantControl.Theme.cs    Brush/template accessors backed by XAML resources
  AIAssistantControl.Sessions.cs Session state, tabs, activate/new/close/reset
  AIAssistantControl.Input.cs    Key handling, ExecuteCommand, EmitTo/HandleOutput (line protocol)
  AIAssistantControl.Reasoning.cs Spinner, reasoning header/panel, steps (BeginStep/FinishStep)
  AIAssistantControl.Output.cs   Answer streaming, bubbles, errors, Log, scroll to bottom
  AIAssistantControl.Agents.cs   Agent menu buttons, stop/icon buttons, context menu
  AIAssistantControl.Buttons.cs  YouTube-style pill button factory + action bars (Copy / New chat / Reset)
  AgentProviderSource.cs         Agent/session source interfaces + AgentOutput line protocol
```

## Build and deploy

```powershell
dotnet build "AI.Assistant.sln"
```

- Target: **.NET Framework 4.8**, `x64`.
- Output: `__out__\standalone\`.
- `PostBuildEvent` copies `AI.Assistant.dll`, `AI.Assistant.ins`, `AI.Assistant.rcs`,
  `agents.json`, `AltiumContext.md`, `.config`, `Altium.SDK.dll` and
  `Newtonsoft.Json.dll` into `$(ExtensionDeployDir)`
  (the extension folder of a specific Altium install).
- **Important:** `Altium.SDK.dll` must reach BOTH the output folder and the extension
  folder (`Private=True`), otherwise Altium cannot load the assembly.
- After a build **restart Altium Designer** - the running process locks the DLL and the
  new one will not be picked up.

## Critical requirements (lessons from bugs)

1. **`IPluginFactory` and `PluginFactory` MUST be in `namespace CSharpPlugin`** -
   otherwise Altium cannot find the entry point and the panel will not appear.
2. **`Altium.SDK.dll` version must match the installed Altium build**
   (see `PublicKeyToken`/`Version` in the `.csproj`). Keep `SpecificVersion=True`.
3. **Verify the panel**: it appears under `View -> Panels -> PCB`/`Client`
   (category set in the `.ins`: `Category = '&Client'`).
4. The panel `Name` in the `.ins` (`PanelInfo.Name`) must match `PanelName`
   in the panel class (`MCPanel.PanelName = "MCPanel"`).
5. **Do not commit after every change** - only when explicitly asked by the user.

## How MCP works

- Transport: HTTP + Server-Sent Events (SSE) on `http://localhost:<port>/`
  - `GET /sse` - client connects (also `GET /` legacy handshake)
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
2. Add a `Hints[m.Name]` description in `SdkToolGenerator.cs` so the tool has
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
  runs up to 30 iterations of LLM->tool_calls->tool results, and streams lines via
  the `@@STEP@@`/`@@RESULT@@`/`@@ANSWER@@`/`@@ERROR@@` protocol to the WPF control.
- `LLMClient` supports OpenAI-compatible APIs and Anthropic. Local servers
  (Ollama/LM Studio/llama.cpp) are auto-detected by the base URL.
- Agent profiles and sessions persist in `%ProgramData%\AI Assistant\`
  (`agents.json`, `active_agent.txt`). Editing profiles is done via `AgentSettingsForm`.

## Conventions

- UI strings: English (Claude Code style).
- Code comments only where necessary; public API has XML doc comments.
- Namespace: `AI.Assistant` (plugin), `AI.Assistant.Controls` (WPF controls).
- Assembly: `AI.Assistant.dll`.
- Log file: `%ProgramData%\AI Assistant\ai_assistant.log` via `ServerLog`.
- No Cyrillic in the repository (all source/docs are English).
