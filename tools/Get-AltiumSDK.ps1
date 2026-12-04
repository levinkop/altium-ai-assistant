<#
.SYNOPSIS
  Fetches Altium SDK reference assemblies into .\SDK\Current\.

.DESCRIPTION
  The plugin can be built against the SDK from an installed Altium version.
  A strong-named SDK does not produce a binary compatible with older unsigned assemblies.
  Altium's SDK assemblies are
  proprietary and are NOT redistributed in this repository, so contributors must
  copy them from a local Altium Designer installation before building.

  The script locates Altium Designer automatically (registry + default install
  roots) or uses -AltiumRoot. It copies the three reference-only assemblies:

    - Altium.SDK.Interfaces.dll
    - Altium.Dxp.Classes.dll
    - Altium.Dxp.Interfaces.dll

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\Get-AltiumSDK.ps1

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\Get-AltiumSDK.ps1 -AltiumRoot $env:ALTIUM_ROOT -Verbose
#>
[CmdletBinding()]
param(
    [string]$AltiumRoot,
    [string]$OutDir,
    [switch]$BuildInProgress
)

$ErrorActionPreference = "Stop"
if (-not $OutDir) { $OutDir = Join-Path $PSScriptRoot "..\SDK\Current" }

$Required = @(
    "Altium.SDK.Interfaces.dll",
    "Altium.Dxp.Classes.dll",
    "Altium.Dxp.Interfaces.dll"
)

function Get-AltiumRoot {
    param([string]$Explicit)

    if ($Explicit) {
        if (Test-Path -LiteralPath $Explicit) { return (Resolve-Path -LiteralPath $Explicit).Path }
        throw "AltiumRoot '$Explicit' does not exist."
    }

    $candidates = @()
    foreach ($view in @([Microsoft.Win32.RegistryView]::Registry64, [Microsoft.Win32.RegistryView]::Registry32)) {
        $base = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::LocalMachine, $view)
        try {
            $builds = $base.OpenSubKey('SOFTWARE\Altium\Builds')
            if (-not $builds) { continue }
            try {
                foreach ($name in $builds.GetSubKeyNames()) {
                    $key = $builds.OpenSubKey($name)
                    try {
                        if ([string]$key.GetValue('Installed') -ne 'True') { continue }
                        $path = [string]$key.GetValue('ProgramsInstallPath')
                        if (-not $path) { continue }
                        $version = [version]'0.0'
                        [void][version]::TryParse([string]$key.GetValue('Version'), [ref]$version)
                        foreach ($dir in @((Join-Path $path 'System'), $path)) {
                            $missing = @($Required | Where-Object { -not (Test-Path -LiteralPath (Join-Path $dir $_) -PathType Leaf) })
                            if ($missing.Count -eq 0) { $candidates += [pscustomobject]@{ Path = $path; Version = $version }; break }
                        }
                    } finally { $key.Dispose() }
                }
            } finally { $builds.Dispose() }
        } finally { $base.Dispose() }
    }
    $selected = $candidates | Sort-Object Version -Descending | Select-Object -First 1
    if ($selected) { return $selected.Path }
    throw 'No installed Altium SDK was found. Install Altium Designer or pass -AltiumRoot to a directory containing the SDK assemblies.'
}

function Find-SdkSource {
    param([string]$Root)

    # The SDK assemblies live under <root>\System\ (or the install root itself).
    $dirs = @((Join-Path $Root "System"), $Root)
    foreach ($d in $dirs) {
        if (-not (Test-Path -LiteralPath $d)) { continue }
        $present = @($Required | Where-Object { Test-Path -LiteralPath (Join-Path $d $_) })
        if ($present.Count -eq $Required.Count) { return $d }
    }
    throw "SDK assemblies not found under '$Root' (looked in <root>\System and <root>). Searched for: $($Required -join ', ')."
}

$root = Get-AltiumRoot -Explicit $AltiumRoot
Write-Verbose "Altium installation: $root"
$src = Find-SdkSource -Root $root
Write-Verbose "SDK source directory: $src"

if (-not (Test-Path -LiteralPath $OutDir)) {
    New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
}

foreach ($dll in $Required) {
    $from = Join-Path $src $dll
    $to = Join-Path $OutDir $dll
    Copy-Item -LiteralPath $from -Destination $to -Force
    Write-Host "Copied $dll -> $to"
}

Write-Host ""
Write-Host "SDK ready in $OutDir."
if (-not $BuildInProgress) {
    Write-Host "Now build: dotnet build `"AI.Assistant.sln`" -c Release `"-p:AltiumSDKPath=$OutDir`""
}
