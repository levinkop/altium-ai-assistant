<#
.SYNOPSIS
  Builds AI.Assistant and creates a standalone installer in Releases.

.DESCRIPTION
  Single entry point for building and deploying the plugin. Uses the solution's
  default properties only - no per-machine paths are baked in (the csproj reads
  the Altium SDK from SDK\Current\ by default and outputs to bin\<Configuration>\).

  A regular build does not require elevation or change Altium installations.
  Deploying to an additional folder requires Altium closed and
  overwrites that folder entirely (the csproj DeployToAltium
  target removes it first), so point -DeployTo at an Altium extensions folder
  that holds only this plugin.

.EXAMPLE
  .\build.ps1

.EXAMPLE
  .\build.ps1 -Configuration Debug

.EXAMPLE
  .\build.ps1 -DeployTo "$env:APPDATA\Altium\Extensions\AI.Assistant"

.EXAMPLE
  .\build.ps1 -Installer
#>
[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [string]$DeployTo,
    [switch]$Installer
)

$ErrorActionPreference = "Stop"

$root = $PSScriptRoot
$sln = Join-Path $root "AI.Assistant.sln"

# -Installer is retained for compatibility; every regular build now packages setup.
$args = @("build", $sln, "-c", $Configuration, "-nologo")
if ($DeployTo) {
    $args += "/p:AltiumExtensionsDir=$DeployTo"
}

& dotnet $args
exit $LASTEXITCODE
