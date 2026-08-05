# AI Assistant for Altium Designer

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
- **MCP server** — JSON-RPC 2.0 + SSE at `http://localhost:9100/`. Exposes
  `initialize`, `tools/list`, `tools/call`, `resources/list`, `resources/read`.
- **100+ PCB tools** — board info, components, nets, layers, selection/zoom,
  primitives add/delete, measurements, manual routing (topology, fanout, diff
  pairs), design rules + DRC, repour, ECO batching.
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
  (`Skills/*.md`).

## Requirements

- Altium Designer (17–25+). The assembly is IL-only `AnyCPU`, so it runs in the
  32-bit AD17 process and the 64-bit AD18+ processes.
- .NET Framework 4.8 targeting pack to build (any machine, since references are
  build-time only).
- An LLM provider: any OpenAI-compatible API, Anthropic, or a local server
  (Ollama / LM Studio / llama.cpp).

## Getting started

1. Build the plugin:

   ```powershell
   dotnet build "AI.Assistant.sln"
   ```

   The `PostBuildEvent` deploys the output into the extension folder of your
   Altium installation.

2. Restart Altium Designer. The panel appears under
   **View -> Panels -> Client -> AI Assistant**.

3. Open the panel, pick an agent profile (or add one with your LLM API key in
   **Agent -> Settings**), and start typing. A plain message goes to the agent;
   the `ai:` prefix does the same explicitly.

4. External MCP clients connect to `http://localhost:9100/` (see
   `GET /sse` for the handshake). Test with `GET /health`.

## Multi-version support

- AD17's `Altium.Dxp.*` assemblies are **unsigned**; AD18+'s are **strong-named**.
  A DLL built against one SDK fails to load in the other, so builds are
  per-version even though the source is universal.
- AD21+ (default): `dotnet build "AI.Assistant.sln"`
- AD17: build with `-p:AltiumSDKPath="C:\Program Files (x86)\Altium\AD17\System"`
  and copy the output to the AD17 extension folder.
- **Multi-version deploy**: build each version against its own SDK and copy the
  matching output into the version's `%ProgramData%\Altium\<install>\Extensions\AI.Assistant`
  folder(s). Close all Altium Designer instances before copying - a running instance
  locks the plugin DLL and the copy will fail.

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
UI\             WPF chat panel (MVVM, runtime-loaded XAML)
agents.json     LLM provider profiles (deployed alongside the plugin)
```

## Adding an MCP tool

1. Add a public static method to the right `AltiumHelper.*` partial file
   (params must be simple: string/number/bool/enum, at most 3).
2. Add a `Hints[m.Name]` description in `Altium/SdkToolGenerator.cs` (core hints)
   or `Altium/SdkToolHints.cs` (extended per-domain hints).
3. The tool name becomes the snake_case of the method name (e.g. `ShowPcbComponent`
   -> `show_pcb_component`).
4. Rebuild, restart Altium, check `tools/list` over the MCP endpoint.

## Configuration

- `App.config` — port, autostart, LLM defaults.
- Agent profiles and sessions persist in the plugin data folder
  (`agents.json`, `active_agent.txt`): next to the plugin DLL when writable,
  otherwise `%LOCALAPPDATA%\AI Assistant\`.
- Logs: `%TEMP%\AI Assistant\ai_assistant.log`.

## License

[MIT](LICENSE)
