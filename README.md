# AI Assistant for Altium Designer

[![CI](https://github.com/levinkop/altium-ai-assistant/actions/workflows/ci.yml/badge.svg)](https://github.com/levinkop/altium-ai-assistant/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-green.svg)](LICENSE)

AI Assistant is an MCP (Model Context Protocol) server plugin for Altium Designer
(any version). It turns Altium Designer into an AI-driven design environment: an
LLM agent can inspect and modify your schematic and PCB through a built-in chat
panel, and any external MCP client (Claude Code, OpenCode, etc.) can talk to the
same tools over HTTP.

The plugin is implemented as an Altium panel (C#/.NET Framework 4.8, `AnyCPU`,
version-neutral).

## Features

- **In-panel chat UI** — Claude Code / OpenCode style WPF panel with markdown
  rendering, streaming answers, steps, reasoning and plan sections.
- **Autonomous agent** — an LLM loop (up to 40 iterations) that plans, calls tools
  and reports back. Supports OpenAI-compatible APIs and Anthropic (Ollama,
  LM Studio, llama.cpp auto-detected by base URL).
- **MCP server** — JSON-RPC 2.0 over HTTP, speaking every protocol revision up to
  **`2026-07-28`** (`2024-11-05`, `2025-03-26`, `2025-06-18`, `2025-11-25` and
  `2026-07-28`; the newest is offered and older clients are served unchanged).
  Legacy SSE handshake on `GET /sse` plus the modern **Streamable HTTP** transport
  on `POST /mcp` (session ids, response and notifications over one stream).
  Implements `initialize`, `server/discover`, `tools/list`, `tools/call`,
  `resources/list` + `resources/templates` + `resources/read` (including
  `altium://docs/{topic}`), `resources/subscribe`/`unsubscribe`,
  `subscriptions/listen`, `prompts/list` + `prompts/get`, `completion/complete`,
  `roots/list`, the **logging** capability (`notifications/message`,
  `logging/setLevel`) and **progress** notifications for `tools/call`
  (`notifications/progress` with `_meta.progressToken`). Long-running
  `tools/call` requests can be aborted with `notifications/cancelled`
  (cancelled calls get no response, per the spec). Cross-origin browser requests
  are rejected unless `MCPAuthToken` is set (CSRF protection).
  - **2026-07-28 additions** — stateless request envelope (protocol version +
    client capabilities in request `_meta`, no `initialize` handshake), mandatory
    `resultType` on results, `ttlMs`/`cacheScope` cache hints, echoed
    `serverInfo` in result `_meta`, `Mcp-Method`/`Mcp-Name`/`MCP-Protocol-Version`
    header validation (error `-32020`), new reserved error codes (`-32021`
    missing client capability, `-32022` unsupported protocol version),
    **Multi Round-Trip Requests** (`InputRequiredResult` with `inputRequests`/
    `requestState`) used for elicitation-based destructive-tool approval, the
    **Tasks extension** (`io.modelcontextprotocol/tasks` → `tasks/get`,
    `tasks/update`, `tasks/cancel`) for long-running tools, and
    `<title>`/`outputSchema`/`structuredContent` on tools.
- **Destructive-action approval** — with `MCPApprovalMode=ask` every high-risk call
  (deletes, repours, ECO batches, `sdk_invoke`, DB writes, checkpoint restore) is
  confirmed in the panel before it runs; headless calls are denied. Default `off`
  keeps the classic no-confirmation behavior. With a protocol `2026-07-28` client
  that declares the `elicitation` capability the confirmation is instead issued as
  an MRTR elicitation request (`MCPApprovalElicitation=false` forces the in-panel
  broker).
- **Design checkpoints** — `checkpoint_create` snapshots the project before risky work
  (auto-snapshot before each agent run), `checkpoint_list`/`checkpoint_restore` roll a
  bad change back, `checkpoint_delete` prunes.
- **225+ design tools** - ~68 PCB, 35 schematic, 19 library, 14 rules/DRC, 8 stackup,
  7 classes, 6 routing, plus BOM, project, docs and agent tool families. Board info,
  components, nets, layers, selection/zoom, primitives add/delete (track, via, arc, fill,
  region/cutout, keepout, pad, text), measurements, manual routing (topology, fanout,
  diff pairs), design rules + DRC, repour, ECO batching. End-to-end flow: define the board
  outline (`pcb_set_board_outline`), import the netlist from the schematic
  (`pcb_update_from_schematic`), annotate parts (`sch_annotate`), add silkscreen text
  (`pcb_add_text`) and create nets (`pcb_create_net`).
- **Schematic authoring** - hierarchical sheets (`sch_add_hierarchical_sheet`,
  `sch_add_sheet_symbol`, `sch_add_sheet_entry`), buses, text frames, No-ERC directives,
  compile masks, parameter-set directives, footprint models, delete/update of wires,
  labels, junctions, ports and components.
- **Layer stack editing** - full stack read/write: add/remove signal and plane layers,
  copper thickness, dielectric material/height/Dk, plane nets, layer pairs, stack style.
- **Classes & any rule** - net/component/differential-pair classes with add/remove/delete
  and a generic `pcb_rule_create` for every `TRuleKind` (clearance, width, diff-pair,
  height, hole size, solder/paste mask, courtyard, routing via, impedance, ...), plus
  rule inspection/export.
- **Fabrication outputs** - output jobs and one-call export: Gerber, NC drill, ODB++,
  IPC-2581, pick & place, test points, PDF, netlist, BOM (`pcb_export_outputs`,
  `outjob_*`) and STEP 3D export (`pcb_export_step`).
- **Assembly variants** - create/select/delete variants, mark DNP/alternate components,
  variant-aware BOM with fitted/DNP/alternate columns.
- **Library graphics & 3D** - silkscreen/courtyard/RefDes around pads, free footprint and
  symbol graphics, extruded and STEP 3D bodies, symbol/footprint deletion.
- **BOM & QA** — BOM extract/group/validate, JSON+CSV export, `BomCompare`,
  design health report, component overlap / unrouted checks, BOM<->PCB alignment.
- **Component DB** — `.DbLib` / `.SVNDbLib` tables, query, schema, add/update/delete.
- **Libraries** — SchLib/PcbLib listing, symbol/footprint creation, IPC-7351
  footprint generator.
- **Docs & web** — offline Altium docs cache (search/ask/crawl), datasheet fetch
  and pin-table parsing, web search.
- **Low-level SDK access** — `sdk_invoke` reflection-based tool for arbitrary
  Altium.SDK calls.
- **Agent memory & skills** — persistent sessions, profiles, and reusable skills
  (`Skills/*.md`), including engineering **reference skills** (`reference-standards`,
  `electrical-calc`, `component-selection`, `dfm-check`, `power-design`,
  `high-speed-design`, `rules-setup`, `footprint-from-datasheet`, `review-and-fix`,
  `project-kickoff`, `library-audit`, `bom-enrich`). The same reference content is
  served to MCP clients as the `altium://reference/{topic}` resource.
- **Engineering checks** — `pcb_check_silkscreen` (overlay text vs pads),
  `pcb_rule_coverage` (nets/classes without rules), `pcb_net_length_target` (length
  matching), `pcb_rule_create_annular_ring` / `pcb_rule_create_mask`,
  `pcb_add_stitching_vias` (plane stitching), `bom_import` (apply BOM data in batch),
  `design_report_export` (markdown design report).

- **Not exposed by the version-neutral SDK** — interactive/auto routing, circuit
  simulation, MCAD co-design/STEP import onto components, multi-board and panelization,
  DRC waivers, and true schematic connectivity extraction (use `project_compile` +
  `pcb_update_from_schematic`). `sdk_invoke` / `run_command` remain the escape hatch for
  one-off gaps; the netlist-import ECO dialog is interactive on some Altium versions.

## Requirements

- Altium Designer (17–25+). The assembly is IL-only `AnyCPU`, so it runs in the
  32-bit AD17 process and the 64-bit AD18+ processes.
- An Altium Designer installation to obtain the SDK assemblies from
  (`tools\Get-AltiumSDK.ps1`).
- .NET Framework 4.8 targeting pack to build (any machine, since references are
  build-time only).
- An LLM provider: any OpenAI-compatible API, Anthropic, or a local server
  (Ollama / LM Studio / llama.cpp).

## Building from source

> **Altium SDK note:** Altium's SDK assemblies are proprietary and are **not
> distributed** in this repository. Fetch them once from your local Altium
> Designer installation before building:

```powershell
# 1. Fetch SDK assemblies from the local installation (build-time references only)
powershell -ExecutionPolicy Bypass -File tools\Get-AltiumSDK.ps1
#    If Altium is installed outside the default locations:
#    powershell -ExecutionPolicy Bypass -File tools\Get-AltiumSDK.ps1 -AltiumRoot $env:ALTIUM_ROOT

# 2. Build
dotnet build "AI.Assistant.sln" -c Release
```

If more than one version is installed, use `-AltiumRoot` to select one. The script
copies references into `SDK\Current\`. Alternatively, build directly against an
installation without copying its SDK:

```powershell
dotnet build AI.Assistant.sln -c Release "-p:AltiumSDKPath=$env:ALTIUM_SDK_PATH"
```

Restore the `packages.config` NuGet dependencies in Visual Studio or with
`nuget restore AI.Assistant.sln` if they are not already available.

The package is produced in `bin\Release\`. Its compatibility depends on the SDK
used to build it; see [SDK compatibility](#sdk-compatibility). Copy the folder into
the Altium extension directory and restart Altium Designer.

Deploying is **opt-in** (a plain build never touches ProgramData or any system
folder, so it works without an elevated shell). Use `build.ps1` or pass
`AltiumExtensionsDir` to copy the package straight into an extensions folder:

```powershell
# Copy into an Altium extensions folder (close Altium Designer first):
.\build.ps1 -DeployTo "$env:ALTIUM_EXTENSIONS_DIR\AI.Assistant"
# or the equivalent msbuild call:
dotnet build "AI.Assistant.sln" "-p:AltiumExtensionsDir=$env:ALTIUM_EXTENSIONS_DIR\AI.Assistant"
```

## Getting started

For a local development installation on Windows, close all Altium Designer
instances and run `install-all.bat` as administrator. It discovers installed
builds in the Windows registry, builds separately against each installation's
SDK, copies the package to its ProgramData extensions directory, and registers it
in `ExtensionsRegistry.xml`. Run `install-all.bat -ListOnly` to inspect the
detected installations without changing them. The installer reports failures;
if installation fails partway through, rerun it after resolving the error.

1. Install the plugin as described above (or use a pre-built release).
2. Restart Altium Designer. The panel appears under
   **View -> Panels -> Client -> AI Assistant**.

3. Open the panel, pick an agent profile (or add one with your LLM API key in
   **Agent -> Settings**), and start typing. A plain message goes to the agent;
   the `ai:` prefix does the same explicitly.

4. External MCP clients connect to `http://localhost:9100/` (see
   `GET /sse` for the handshake). Test with `GET /health`.

## SDK compatibility

- AD17's `Altium.Dxp.*` assemblies are **unsigned**; AD18+'s are **strong-named**
  (`PublicKeyToken=51600b9dd346ed18`).
- `AltiumSDKPath` selects the SDK reference directory. By default the project uses
  `SDK\Current\`, falling back to the legacy `SDK\AD17\` when it is absent.
- Compiling against unsigned AD17 assemblies emits weak references that can bind to
  matching strong-named assemblies in newer versions. Runtime behavior must still be
  verified against the target Altium version.
- Some newer installations contain SDK assemblies targeting a newer .NET runtime.
  This project targets .NET Framework 4.8; MSBuild may report framework assembly
  conflicts with those SDKs. A successful compile does not establish runtime
  compatibility. Use a compatible SDK and verify the plugin in the target version.
- The reverse is NOT true: a DLL built against the strong-named SDK emits a
  strong-named reference that will not bind to AD17's unsigned assemblies. Hence the
  use the unsigned AD17 SDK when a single binary must also support AD17.
- **Deploy**: close all Altium Designer instances, then copy the whole `bin\Release\`
  folder into the target Altium's extension folder (e.g.
  `%ProgramData%\Altium\<install>\Extensions\AI.Assistant` or the shared
  `%APPDATA%\Altium\Extensions\AI.Assistant`). Restart Altium Designer - a running
  instance locks the plugin DLL.

> Reference only version-neutral SDK assemblies from `$(AltiumSDKPath)`
> (`Altium.SDK.Interfaces`, `Altium.Dxp.*`; **not** `Altium.Edp.*`), all
> `SpecificVersion=False`, `Private=False`. Do **not** reference `Altium.SDK.dll`.

## Repository layout

```
Agent\          Agent loop, LLM clients (streaming), profiles/sessions, skills, memory
Altium\         AltiumHelper facade + domain partials, sdk_invoke, tool generator
Design\         ECO engine, footprint generator, design JSON
Main.cs         Altium plugin entry point (IPluginFactory / PluginFactory)
Panel\          Panel registration (MCPanel, MCPanelForm)
Server\         MCP server (async HTTP/SSE/JSON-RPC), tool registry, settings, logging
Shared\         Composition root (App), thread marshalling, capability probe,
                tool-result model, JSON util, agent file locator
Skills\         Agent skills (design review, BOM review, routing, datasheets)
tools\          Developer scripts (Get-AltiumSDK.ps1 fetches the build SDK)
UI\             WPF chat panel (MVVM, runtime-loaded XAML)
```

> The `SDK\` folder holds build-time references only and is **not** part of the
> repository (see `SDK\README.md`).

## Contributing

Contributions are welcome. Please keep changes small and focused:

- **No Cyrillic** in source files; UI strings and docs in English.
- Keep the codebase free of machine-specific paths; use `Environment.GetFolderPath`
  and `MCPSettings.DataDir` instead of hardcoded `C:\...`.
- Do not commit the Altium SDK assemblies or any API keys.
- When adding an MCP tool, follow [Adding an MCP tool](#adding-an-mcp-tool).
- Describe the change and how it was tested in the pull request. Include the Altium
  version when reporting behavior observed in the application. CI checks repository
  hygiene; it cannot compile or exercise the plugin without the proprietary SDK.

## Security

- API keys are stored only in the user profile (`MyDocuments\AltiumMCP\agents.json`),
  never in the repository.
- API keys and Google OAuth tokens in that file are stored as profile data, not in
  an encrypted credential vault. Protect access to the file and do not share it.
- The MCP server binds to `localhost` only (loopback) by default; set `MCPBindHost`
  to expose it on the network (and set `MCPAuthToken` in that case). Cross-origin
  browser requests are rejected unless a token is configured.
- `MCPApprovalMode=ask` confirms destructive calls in the panel before they run.
  The default is `off`; the agent and MCP clients can modify designs. Review changes
  and keep independent backups before using them on valuable projects.

Please report security issues privately to the repository maintainers. Do not include
API keys, tokens, proprietary design files, or unredacted logs in public issues.

## Adding an MCP tool

1. Add a public static method to the right `AltiumHelper.*` partial file
   (params must be simple: string/number/bool/enum, at most 3).
2. Add a `Hints[m.Name]` description in `Altium/SdkToolGenerator.cs` (core hints)
   or `Altium/SdkToolHints.cs` (extended per-domain hints).
3. The tool name becomes the snake_case of the method name (e.g. `ShowPcbComponent`
   -> `show_pcb_component`).
4. Rebuild, restart Altium, check `tools/list` over the MCP endpoint.

## Configuration

PCB positions exposed by the tools are absolute board coordinates in millimetres.
They are not adjusted for the user-defined origin shown in the PCB editor. The
`get_board_info` result includes `OriginX_mm` and `OriginY_mm`: subtract these
values from an absolute position to obtain editor-relative coordinates, or add
them to an editor-relative position before passing it to a tool. Distances,
sizes, and relative moves are unaffected by the origin. Footprint-library
coordinates remain local to the footprint.

- `App.config` — port, autostart, LLM defaults, plus the MCP security knobs:
  `MCPBindHost` (loopback by default), `MCPAuthToken`, `MCPMaxBodyBytes`,
  `MCPMaxConcurrentRequests`, `MCPLogLevel` (MCP logging capability, default `none`),
  `MCPApprovalMode` (`off` | `ask` | `always-deny`), `MCPApprovalElicitation`
  (use MRTR elicitation for approval when the client supports it),
  `MCPTaskTools` (dispatch long-running tools via the Tasks extension),
  `MCPAutoCheckpoint`, `MCPContextSummary` (LLM summarization of long histories).
- Agent profiles and sessions persist in the plugin data folder
  (`agents.json`, `active_agent.txt`): `MyDocuments\AltiumMCP\`.
- Logs: `MyDocuments\AltiumMCP\ai_assistant.log`.
- Checkpoints: `MyDocuments\AltiumMCP\checkpoints\` (keep the newest 20).

## License

[MIT](LICENSE)
