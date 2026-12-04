# AI Assistant for Altium Designer

[![CI](https://github.com/levinkop/altium-ai-assistant/actions/workflows/ci.yml/badge.svg)](https://github.com/levinkop/altium-ai-assistant/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-green.svg)](LICENSE)

<img width="1514" height="837" alt="AI Assistant panel in Altium Designer" src="https://github.com/user-attachments/assets/9abe52d9-3c62-4f31-8ccd-06026be18bd9" />

AI Assistant adds an AI chat panel to Altium Designer. Ask a model to inspect and edit schematics, PCBs, and libraries, run design checks, or prepare manufacturing outputs. A local [Model Context Protocol (MCP)](https://modelcontextprotocol.io/) server also makes these tools available to external MCP clients.

## Install

You need Windows, Altium Designer, and .NET Framework 4.8. Start each target Altium installation once, then close all Altium instances before installing the plugin.

### Using the installer

Run `AI.Assistant.Setup.<version>.exe`, accept the administrator prompt, and select the Altium versions to install.

### Building from source

1. Clone this repository. Install the .NET Framework 4.8 targeting pack and .NET SDK, or Visual Studio with the **Desktop development with .NET** workload.
2. Open and build `AI.Assistant.sln` in Visual Studio, or run:

   ```powershell
   dotnet build AI.Assistant.sln -c Release
   ```

3. Run `Install.bat` from the repository root and accept the administrator prompt. It builds against each detected Altium installation's SDK and installs the plugin.

After either installation method, restart Altium Designer and open the AI panel under **View → Panels → Client**.

## Connect a model

<img width="694" height="513" alt="AI Assistant settings" src="https://github.com/user-attachments/assets/c24a4d62-2bb3-45a2-a440-094892fb92a1" />

1. Open **Settings** from the model menu in the panel.
2. Select your provider and click **Add**.
3. Enter its API key. For a local provider, start your local model server; no API key is required.
4. Check the **Base URL** and **Model**. Use **Refresh** to load available models, or enter a model name manually.
5. Click **Save**, select the profile in the panel, and send your first request.

Supported providers include OpenAI-compatible APIs, Anthropic, OpenCode, DeepSeek, Groq, Mistral, and Together AI. Local servers include Ollama, LM Studio, and llama.cpp. You can edit the base URL and model for a custom endpoint.

## Examples

GIF demonstrations will be added here.

<!-- Add example GIFs below. Use a short heading, describe the task, and attach the GIF under it. -->

## Technical details

### Specifications and capabilities

| Component | Details |
| --- | --- |
| Host | Altium Designer on Windows |
| Runtime | C# / .NET Framework 4.8, AnyCPU |
| Interface | Dockable WPF chat panel |
| Model APIs | OpenAI-compatible and Anthropic |
| MCP server | Local HTTP server with JSON-RPC 2.0, Streamable HTTP, and SSE |
| Default address | `http://localhost:9100/` |
| Design access | Altium SDK, with calls dispatched to Altium's main thread |

The plugin provides tools to inspect and edit schematics, PCBs, components, libraries, nets, and design rules. It can run design checks, inspect connectivity, generate BOMs, and prepare fabrication outputs. Destructive operations support optional approval, and project checkpoints support restoring saved design snapshots.

### Architecture

The plugin is built as one assembly, `AI.Assistant.dll`, from `AI.Assistant.sln`.

- **Panel:** Altium loads the extension through `AI.Assistant.ins`. A Windows Forms host embeds the WPF chat control, which uses MVVM and runtime-loaded XAML.
- **Agent:** the chat command starts an agent loop that sends conversation context and tool definitions to the selected model, executes tool calls, and streams results back to the panel.
- **Design tools:** the `AltiumHelper` facade wraps Altium SDK operations. Public helper methods are registered as MCP tools; `sdk_invoke` provides generic SDK access.
- **MCP server:** external clients call the same design tools over HTTP. They can use the server independently of the model configured in the panel.

### Build and SDK compatibility

The build automatically copies missing SDK references from a detected local Altium installation into `SDK\Current\`. These proprietary assemblies are build-time references and are not distributed with the plugin. To choose a specific installation or SDK directory, see [SDK/README.md](SDK/README.md).

Newtonsoft.Json is restored from NuGet, so the first build needs access to a package source. Build with Visual Studio or:

```powershell
dotnet build AI.Assistant.sln -c Release
```

The plugin package is written to `bin\<Configuration>\`. A normal build also creates `Releases\AI.Assistant.Setup.<version>.exe`; pass `-p:BuildInstaller=false` to skip installer packaging. Building alone does not install the plugin.

The standalone installer packages one plugin build. A build against signed `Altium.Dxp.*` assemblies supports AD18 and later; older hosts need a build against an older unsigned SDK. `Install.bat` builds separately against each detected installation's SDK. Verify compatibility with the Altium versions you use.

`Install.bat -ListOnly` lists detected installations. `Install.bat -BuildOnly` checks the per-installation builds without installing.

### MCP endpoints

| Endpoint | Purpose |
| --- | --- |
| `http://localhost:9100/mcp` | Streamable HTTP MCP transport |
| `http://localhost:9100/sse` | Legacy SSE MCP transport |
| `http://localhost:9100/health` | Server health status |

### Configuration

Server settings are read from the host application's configuration. [App.config](App.config) lists the available keys and defaults.

| Setting | Default | Purpose |
| --- | --- | --- |
| `MCPServerEnabled` | `true` | Enable the MCP server |
| `MCPAutoStart` | `true` | Start the server automatically |
| `MCPBindHost` | `localhost` | HTTP listener bind host |
| `MCPServerPort` | `9100` | HTTP listener port |
| `MCPAuthToken` | Empty | Optional authentication token |
| `MCPApprovalMode` | `off` | Destructive-tool approval: `off`, `ask`, or `always-deny` |
| `MCPAutoCheckpoint` | `true` | Create a project snapshot before an agent run |
| `MCPContextSummary` | `true` | Summarize long agent conversations |

Configure model profiles through **Settings** in the panel. Keep backups of important designs. Keep the server on loopback unless network access is needed and an authentication token is configured.

### User data and removal

Profiles, credentials, sessions, checkpoints, and logs are stored in `Documents\AltiumMCP\`. The log file is `ai_assistant.log`. Credentials are stored as plain text; protect access to this directory. Prompts and design data sent to a cloud provider leave the machine.

Remove a standalone installation through Windows Installed apps. User data is preserved during removal. Installation with `Install.bat` does not create a Windows uninstall entry.

Both installation methods update Altium's `ExtensionsRegistry.xml` using the same editor. It preserves the XML encoding and BOM, validates the result before replacement, and retains an original backup alongside the file.

### Repository layout

| Path | Contents |
| --- | --- |
| `src/Panel/`, `src/UI/` | Altium panel host, WPF view, view models, and behaviors |
| `src/Agent/` | Model clients, agent loop, profiles, and settings |
| `src/Altium/` | SDK wrappers and design tools |
| `src/Server/` | MCP protocol, HTTP transports, and tool registry |
| `src/Shared/`, `src/Design/` | Shared services and design operations |
| `assets/` | Agent prompts and skills |
| `extension/` | Altium extension registration and resources |
| `Install/` | Installer sources, packaging, and registry editor |
| `tools/`, `tests/` | SDK acquisition, validation scripts, and regression tests |
| `SDK/`, `docs/` | SDK reference directory and development notes |

## Contributing and security

See [CONTRIBUTING.md](CONTRIBUTING.md) for development and testing instructions and [SECURITY.md](SECURITY.md) for reporting security issues. Altium Designer and its SDK are proprietary products of Altium; they are not included under this project's license. This project is not affiliated with Altium.

## License

[MIT](LICENSE)
