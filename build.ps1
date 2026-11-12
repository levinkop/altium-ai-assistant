<#
.SYNOPSIS
  Builds the AI.Assistant plugin and optionally deploys the package into an
  Altium extensions folder.

.DESCRIPTION
  Single entry point for building and deploying the plugin. Uses the solution's
  default properties only - no per-machine paths are baked in (the csproj reads
  the Altium SDK from SDK\Current\ (or the legacy SDK\AD17\ fallback) and outputs
  to bin\<Configuration>\).

  Deploying overwrites the target folder entirely (the csproj DeployToAltium
  target removes it first), so point -DeployTo at an Altium extensions folder
  that holds only this plugin.

.EXAMPLE
  .\build.ps1

.EXAMPLE
  .\build.ps1 -Configuration Debug

.EXAMPLE
  .\build.ps1 -DeployTo "$env:APPDATA\Altium\Extensions\AI.Assistant"
#>
[CmdletBinding()]
param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [string]$DeployTo
)

$ErrorActionPreference = "Stop"

$root = $PSScriptRoot
$sln = Join-Path $root "AI.Assistant.sln"

$args = @("build", $sln, "-c", $Configuration, "-nologo")
if ($DeployTo) {
    $args += "/p:AltiumExtensionsDir=$DeployTo"
}

& dotnet $args
exit $LASTEXITCODE
