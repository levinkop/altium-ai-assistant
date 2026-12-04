# AI Assistant for Altium Designer

 [![CI](https://github.com/levinkop/altium-ai-assistant/actions/workflows/ci.yml/badge.svg)](https://github.com/levinkop/altium-ai-assistant/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-green.svg)](LICENSE)


<img width="1514" height="837" alt="AI Assistant panel in Altium Designer" src="https://github.com/user-attachments/assets/9abe52d9-3c62-4f31-8ccd-06026be18bd9" />

AI Assistant adds a chat panel and a local [Model Context Protocol (MCP)](https://modelcontextprotocol.io/) server to Altium Designer. Ask an AI agent to inspect and modify a design from the panel, or connect an MCP client to the same set of tools.

## Install

Start each target Altium installation once, then close all Altium instances. Choose one of these installation methods:

- Run `AI.Assistant.Setup.<version>.exe`, accept the administrator prompt, and select the Altium versions to install.
- Build `AI.Assistant.sln` in Visual Studio or with `dotnet build AI.Assistant.sln -c Release`, then run `Install.bat` from the repository root and accept the administrator prompt. The script also builds against each detected installation's SDK.

Restart Altium Designer and open **View → Panels → Client → AI Assistant**. Configure a provider under **Agent → Settings**. See the installation details below for requirements and removal.

## Set up AI

<img width="694" height="513" alt="AI Assistant settings" src="https://github.com/user-attachments/assets/c24a4d62-2bb3-45a2-a440-094892fb92a1" />

Open **Settings** from the model menu, select a provider and click **Add**. Enter its API key, adjust the model or base URL if needed, and click **Save**. Local providers do not require an API key.

## What it can do

- Inspect and edit schematics, PCBs, components, libraries, nets, and design rules.
- Run design checks, inspect connectivity, generate BOMs, and prepare fabrication outputs.
- Use OpenAI-compatible and Anthropic providers, including supported local model servers.
- Expose design tools to MCP clients, with optional approval for destructive actions and project checkpoints.

## Requirements

- Windows, Altium Designer, and .NET Framework 4.8.
- For building from source: the .NET Framework 4.8 targeting pack and .NET SDK, or Visual Studio with the **Desktop development with .NET** workload.
- Altium SDK assemblies from a local Altium installation. These proprietary files are not included in the repository.
- A configured model provider for the built-in agent. MCP clients can use the server independently.

## Installation details

### Standalone installer

If you have a built `AI.Assistant.Setup.<version>.exe`, run it on the target machine. Start each Altium installation once before installing so its extension registry exists. Close all Altium instances, accept the administrator prompt, and select the versions to install.

The installer packages one plugin build. A build against signed `Altium.Dxp.*` assemblies supports AD18 and later; a build against an older unsigned SDK is needed for older hosts. Test the plugin with the Altium versions you use. See [SDK/README.md](SDK/README.md) for SDK compatibility details.

### Install from source

1. Install the build requirements above and clone this repository.
2. Start each target Altium installation at least once, then close all Altium instances.
3. Run `Install.bat` from the repository root and accept the administrator prompt. It builds the solution against each detected installation's SDK before installing the plugin.
4. Restart Altium and open **View → Panels → Client → AI Assistant**. Configure a provider under **Agent → Settings**.

`Install.bat -ListOnly` displays detected installations. `Install.bat -BuildOnly` checks the per-installation builds without installing. The local installation command does not use PowerShell.

### Removal and user data

Remove a standalone installation through Windows Installed apps. User data is stored in `Documents\AltiumMCP\` and is preserved during removal. The local source installation command installs directly and does not create a Windows uninstall entry.

Both installation methods update Altium's `ExtensionsRegistry.xml` using the same editor. It preserves the XML encoding and BOM, validates the result before replacement, and retains an original backup alongside the file.

## Build

Build with Visual Studio or the .NET CLI. If the SDK references are missing, the build copies them from a detected local Altium installation automatically:

```powershell
dotnet build AI.Assistant.sln -c Release
```

The SDK script selects a detected installation or accepts `-AltiumRoot`; see [SDK/README.md](SDK/README.md). Newtonsoft.Json is restored from NuGet, so the first build needs access to a package source. In Visual Studio, open `AI.Assistant.sln` and build the desired configuration.

The plugin package is written to `bin\<Configuration>\`. A normal build also creates `Releases\AI.Assistant.Setup.<version>.exe`; pass `-p:BuildInstaller=false` to skip installer packaging. Building does not install the plugin locally unless an explicit deployment option is supplied.

## MCP and configuration

The server listens on localhost port 9100 by default:

| Endpoint | Purpose |
| --- | --- |
| `http://localhost:9100/mcp` | Streamable HTTP MCP transport |
| `http://localhost:9100/sse` | Legacy SSE MCP transport |
| `http://localhost:9100/health` | Server health status |

Settings are read from the host application's configuration; [App.config](App.config) lists the available keys and defaults. Destructive-tool approval defaults to `off`; set `MCPApprovalMode` to `ask` for confirmation or `always-deny` to refuse those calls. Keep backups of important designs.

Profiles, credentials, sessions, checkpoints, and logs live in `Documents\AltiumMCP\`. Credentials are not stored in an encrypted vault. Protect access to that directory. Prompts and design data sent to a cloud provider leave the machine. Keep the MCP server on loopback unless network access is needed and configured with an authentication token.

## Repository layout

| Path | Contents |
| --- | --- |
| `src/` | Plugin entry point, Altium integration, MCP server, agent, and WPF UI |
| `assets/` | Agent prompts and skills |
| `extension/` | Altium extension registration and resources |
| `Install/` | Local and standalone installer sources, packaging, and registry checks |
| `tools/`, `tests/` | SDK acquisition, validation scripts, and regression tests |
| `SDK/`, `docs/` | Local SDK reference directory and SDK audit |

## Contributing and security

See [CONTRIBUTING.md](CONTRIBUTING.md) for development and testing instructions and [SECURITY.md](SECURITY.md) for reporting security issues. Altium Designer and its SDK are proprietary products of Altium; they are not included under this project's license. This project is not affiliated with Altium.

## License

[MIT](LICENSE)
