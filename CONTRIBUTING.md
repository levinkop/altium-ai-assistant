# Contributing

Issues and pull requests are welcome. Describe the Altium version, steps to
reproduce, expected behavior, and relevant logs when reporting a problem. Remove
credentials and confidential design data before sharing logs or projects.

Build on Windows with the .NET Framework 4.8 targeting pack, .NET SDK, NuGet,
and a locally installed Altium SDK as described in the [README](README.md).
Builds create a standalone installer in `Releases` without changing Altium
installations. Pass `-p:BuildInstaller=false` to skip packaging. Use
`InstallToAltium.bat` and accept the administrator prompt to install into detected Altium installations.
Do not commit Altium SDK binaries, generated output, credentials, or private
design files. Changes must remain compatible with the version-neutral SDK interfaces.

Run the host-free ToolResult checks with the .NET 10 SDK:

```powershell
dotnet run --project tests/ToolResult.Tests
```

After building against the SDK in `SDK\Current`, run the agent contract checks:

```powershell
powershell -ExecutionPolicy Bypass -File tools\Test-AgentContracts.ps1
```

These checks do not replace testing in Altium. For changes to editor behavior,
describe the Altium versions and manual checks performed in the pull request.
Contributions are accepted under the project's [MIT license](LICENSE).
