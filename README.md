# AI Assistant for Altium Designer

[![CI](https://github.com/levinkop/altium-ai-assistant/actions/workflows/ci.yml/badge.svg)](https://github.com/levinkop/altium-ai-assistant/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-green.svg)](LICENSE)

AI Assistant adds an AI chat panel and an MCP server to Altium Designer. The agent
can inspect and modify schematics, PCBs, and libraries using natural language.

## Installation

1. On Windows, install Altium Designer, the .NET Framework 4.8 targeting pack,
   and the .NET SDK. Restore dependencies with `nuget restore AI.Assistant.sln`
   if needed. Altium's proprietary SDK assemblies are obtained from the local
   installation and are not included in this repository.
2. Close all Altium Designer instances. Run `install-all.bat` as administrator
   from the repository folder. It builds and registers the plugin for detected
   Altium installations. Run `install-all.bat -ListOnly` to list them first.
3. Start Altium Designer and open **View -> Panels -> Client -> AI Assistant**.
4. In the panel, configure an agent and provider in **Agent -> Settings**, then
   enter a request.

To build manually, run `powershell -ExecutionPolicy Bypass -File tools\Get-AltiumSDK.ps1`
followed by `dotnet build AI.Assistant.sln -c Release`. The package is in
`bin\Release\`. Build with the unsigned AD17 SDK if the same package must support
AD17 and newer versions; verify it in the target Altium version.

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
`App.config`. Approval defaults to `off`; use `ask` to confirm destructive calls.
Keep backups of important designs.

Profiles, credentials, checkpoints, and logs are stored in `MyDocuments\AltiumMCP\`.
Credentials are not stored in an encrypted vault; protect access to this folder.

## License

[MIT](LICENSE)
