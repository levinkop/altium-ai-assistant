<#
.SYNOPSIS
  Fetches the unsigned Altium AD17 SDK assemblies needed to build the plugin
  into .\SDK\AD17\.

.DESCRIPTION
  The plugin builds against the unsigned AD17 SDK so that one binary loads in
  every Altium Designer version (AD17 and AD18+). Altium's SDK assemblies are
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
  powershell -ExecutionPolicy Bypass -File tools\Get-AltiumSDK.ps1 -AltiumRoot "D:\Altium\AD17" -Verbose
#>
[CmdletBinding()]
param(
    [string]$AltiumRoot,
    [string]$OutDir = (Join-Path $PSScriptRoot "..\SDK\AD17")
)

$ErrorActionPreference = "Stop"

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

    # Registry: HKLM\SOFTWARE\Altium\Altium Designer (64-bit view)
    $regPaths = @(
        "HKLM:\SOFTWARE\WOW6432Node\Altium",
        "HKLM:\SOFTWARE\Altium"
    )
    foreach ($rp in $regPaths) {
        if (Test-Path $rp) {
            $sub = Get-ChildItem $rp -ErrorAction SilentlyContinue | Sort-Object Name -Descending | Select-Object -First 1
            if ($sub) {
                $ps = Get-ItemProperty $sub.PSPath -ErrorAction SilentlyContinue
                foreach ($pn in @("ProgramFiles", "InstallPath", "InstallDir", "Path")) {
                    if ($ps.PSObject.Properties[$pn] -and $ps.$pn) { return $ps.$pn }
                }
            }
        }
    }

    # Common install roots: try newest Altium version folder.
    $candidates = @()
    $pf32 = $env:ProgramFiles
    $pf64 = ${env:ProgramFiles(x86)}
    if ($pf64) { $candidates += (Join-Path $pf64 "Altium") }
    if ($pf32 -and $pf32 -ne $pf64) { $candidates += (Join-Path $pf32 "Altium") }
    foreach ($root in $candidates) {
        if (Test-Path -LiteralPath $root) {
            $ver = Get-ChildItem -LiteralPath $root -Directory -ErrorAction SilentlyContinue |
                Sort-Object { if ($_.Name -match '^AD(\d+)$') { [int]$Matches[1] } else { 0 } } -Descending |
                Select-Object -First 1
            if ($ver) { return $ver.FullName }
        }
    }
    throw "Altium Designer not found. Pass -AltiumRoot <path to Altium installation>."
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
Write-Host "SDK ready in $OutDir. Now build:"
Write-Host "  dotnet build `"AI.Assistant.sln`""
