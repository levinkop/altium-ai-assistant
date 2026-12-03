# AI Assistant for Altium Designer

[![CI](https://github.com/levinkop/altium-ai-assistant/actions/workflows/ci.yml/badge.svg)](https://github.com/levinkop/altium-ai-assistant/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-green.svg)](LICENSE)

AI Assistant adds an AI chat panel and an MCP server to Altium Designer. The agent
can inspect and modify schematics, PCBs, and libraries using natural language.

## Installation

1. On Windows, install Altium Designer, the .NET Framework 4.8 targeting pack,
   and the .NET SDK. Altium's proprietary SDK assemblies are obtained from the local
   installation and are not included in this repository.
2. Close all Altium Designer instances. Run `install-all.bat` as administrator
   from the repository folder. It builds and registers the plugin for detected
   Altium installations. Run `install-all.bat -ListOnly` to list them first.
3. Start Altium Designer and open **View -> Panels -> Client -> AI Assistant**.
4. In the panel, configure an agent and provider in **Agent -> Settings**, then
   enter a request.

To build the plugin and standalone installer from the command line, copy the SDK
from an installed Altium version and build:

```powershell
powershell -ExecutionPolicy Bypass -File tools\Get-AltiumSDK.ps1
dotnet build AI.Assistant.sln -c Release -p:AltiumSDKPath=SDK\Current
```

The build creates a standalone installer in `Releases\` without modifying Altium
installations or requiring administrator rights. Use `install-all.bat` to build
against each detected installation's SDK and install locally. Start each Altium
installation at least once before installing and restart Altium afterwards.

The package is in `bin\Release\`. The SDK script selects the newest detected
installation unless `-AltiumRoot` is specified. The project's default SDK path
is `SDK\Current`. SDK assembly signing differs between versions; `install-all.bat`
builds separately for each detected installation. See [SDK/README.md](SDK/README.md).
The build restores Newtonsoft.Json from NuGet automatically and requires network
access on the first build. In Visual Studio, install the **Desktop development
with .NET** workload and set `AltiumSDKPath` if the SDK is not in `SDK\Current`.

## Standalone installer

Build `AI.Assistant.sln` in Visual Studio (Debug or Release), or run:

```powershell
dotnet build AI.Assistant.sln -c Release
```

Every regular build creates `Releases\AI.Assistant.Setup.<version>.exe`.
The installer is compiled from `Install\Setup.cs` using the .NET Framework C#
compiler and embeds the plugin package. Inno Setup and `.iss` scripts are not
required. `build.ps1` produces the same output. To skip packaging, pass
`-p:BuildInstaller=false`.

Run the EXE on the target machine with .NET Framework 4.8 installed. Setup requests
administrator rights, lists Altium versions from both registry views, installs the
selected versions, and updates `ExtensionsRegistry.xml`. Start each Altium version
once before installing and close all Altium instances during installation/removal.
Remove the plugin through Windows Installed apps; user data in
`MyDocuments\AltiumMCP` is preserved. The setup executable retained for uninstall
is removed at the next reboot.

The package uses one build. Signed Altium.Dxp references restrict it to AD18+;
use an unsigned older SDK to include older hosts. This restriction is detected
automatically. For separate builds against each local SDK, use `install-all.bat`.
Packaging verifies the embedded payload and exercises registration, repeated
registration, and removal against temporary XML files without modifying Altium.
Registry edits preserve the original encoding, BOM, XML declaration, and every
byte outside the AI Assistant entry. The replacement is parsed and validated
before an atomic file replacement; the original is retained alongside the XML
as `*.ai-assistant.<timestamp>.<id>.bak`. Invalid or unsupported XML is rejected
without overwriting it. The standalone EXE and `install-all.bat` share this editor.

## Features

- AI agent with OpenAI-compatible, Anthropic, and local model providers.
- Schematic and PCB inspection and editing, libraries, design checks, BOM, and
  fabrication outputs.
- MCP access for external clients, with checkpoints and optional approval for
  destructive actions.

## Configuration

External MCP clients can connect to `http://localhost:9100/mcp` (Streamable HTTP)
or `http://localhost:9100/sse` (legacy SSE). Check `http://localhost:9100/health`
for server status. Settings, including the port and `MCPApprovalMode`, are in
the host application's configuration (see `App.config` for available keys).
Approval defaults to `off`; use `ask` to confirm destructive calls.
Keep backups of important designs.

Profiles, credentials, checkpoints, and logs are stored in `MyDocuments\AltiumMCP\`.
Credentials are not stored in an encrypted vault; protect access to this folder.
Prompts and design data supplied to a cloud provider are sent to that provider.
The local MCP server can modify designs; keep it on loopback unless access is
appropriately controlled, and configure an authentication token for network access.

## Development and reporting

See [CONTRIBUTING.md](CONTRIBUTING.md) for build and test instructions and
[SECURITY.md](SECURITY.md) for reporting security issues.

Altium Designer and its SDK are proprietary products of Altium; they are not
included under this project's license. This project is not affiliated with Altium.

## License

[MIT](LICENSE)
