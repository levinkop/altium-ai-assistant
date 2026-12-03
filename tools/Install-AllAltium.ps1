<#
.SYNOPSIS
  Builds and registers AI Assistant for every installed Altium Designer build.
.DESCRIPTION
  Run from an elevated prompt with Altium Designer closed. -ListOnly prints the
  detected installations without building or installing anything.
#>
[CmdletBinding()]
param([switch]$ListOnly, [string]$BuildOutput)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$solution = Join-Path $projectRoot 'AI.Assistant.sln'
$commonData = [Environment]::GetFolderPath('CommonApplicationData')
$extensionId = 'F1E2D3C4-B5A6-7890-ABCD-EF1234567890'
$requiredSdk = @('Altium.SDK.Interfaces.dll', 'Altium.Dxp.Classes.dll', 'Altium.Dxp.Interfaces.dll')

function Get-Installations {
    $seen = @{}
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
                        $application = [string]$key.GetValue('Application')
                        $programs = [string]$key.GetValue('ProgramsInstallPath')
                        if ([string]::IsNullOrWhiteSpace($application)) { throw "Missing Application for $name." }
                        if ([IO.Path]::IsPathRooted($application) -or $application -match '(^|[\\/])\.\.([\\/]|$)') {
                            throw "Invalid Application path for $name."
                        }
                        $extensions = Join-Path (Join-Path $commonData $application) 'Extensions'
                        if ($seen.ContainsKey($extensions)) { continue }
                        $seen[$extensions] = $true
                        [pscustomobject]@{
                            Name = $name
                            Version = [string]$key.GetValue('Version')
                            Sdk = if ($programs) { Join-Path $programs 'System' } else { '' }
                            Extensions = $extensions
                        }
                    } finally { $key.Dispose() }
                }
            } finally { $builds.Dispose() }
        } finally { $base.Dispose() }
    }
}

function Register-Extension([string]$registryPath, [string]$destination, [string]$version) {
    if (-not ('AI.Assistant.Setup.AltiumExtensionRegistry' -as [type])) {
        Add-Type -Path (Join-Path $projectRoot 'Install\AltiumExtensionRegistry.cs') -ReferencedAssemblies System.Xml.Linq, System.Xml, System.Core
    }
    [AI.Assistant.Setup.AltiumExtensionRegistry]::Update($registryPath, $destination, $version, $false)
}

try {
    $installations = @(Get-Installations)
    if ($installations.Count -eq 0) { throw 'No installed Altium Designer builds found in the registry.' }
    foreach ($installation in $installations) { Write-Host "$($installation.Name) ($($installation.Version)): $($installation.Extensions)" }
    if ($ListOnly) { exit 0 }
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Run install-all.bat as administrator.' }
    if (Get-Process -Name X2 -ErrorAction SilentlyContinue) { throw 'Close all Altium Designer instances before installation.' }
    foreach ($installation in $installations) {
        if (-not $BuildOutput) { foreach ($dll in $requiredSdk) {
            if (-not $installation.Sdk -or -not (Test-Path -LiteralPath (Join-Path $installation.Sdk $dll))) {
                throw "SDK assembly $dll not found for $($installation.Name): $($installation.Sdk)"
            }
        }
        }
        if (-not (Test-Path -LiteralPath (Join-Path $installation.Extensions 'ExtensionsRegistry.xml'))) {
            throw "ExtensionsRegistry.xml not found for $($installation.Name). Start Altium once before installing."
        }
    }
    if ($BuildOutput) {
        $BuildOutput = [IO.Path]::GetFullPath($BuildOutput)
        if (-not (Test-Path -LiteralPath (Join-Path $BuildOutput 'AI.Assistant.dll'))) { throw "Build output missing: $BuildOutput" }
    } else {
    $stage = Join-Path (Join-Path $projectRoot '__out__') ('install-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $stage -Force | Out-Null
    for ($i = 0; $i -lt $installations.Count; $i++) {
        $installation = $installations[$i]
        $output = Join-Path $stage ([string]$i)
        Write-Host "Building for $($installation.Name)..."
        & dotnet build $solution -c Release -t:Rebuild -p:InstallAllAltium=false -p:BuildInstaller=false "-p:AltiumSDKPath=$($installation.Sdk)" "-p:OutputPath=$output\" -nologo
        if ($LASTEXITCODE -ne 0) { throw "Build failed for $($installation.Name). No installations were changed." }
        if (-not (Test-Path -LiteralPath (Join-Path $output 'AI.Assistant.dll'))) { throw "Build output missing for $($installation.Name)." }
    }
    }
    if (Get-Process -Name X2 -ErrorAction SilentlyContinue) { throw 'Altium Designer started during the build. Close it and run the installer again.' }
    for ($i = 0; $i -lt $installations.Count; $i++) {
        $installation = $installations[$i]
        $output = if ($BuildOutput) { $BuildOutput } else { Join-Path $stage ([string]$i) }
        $destination = Join-Path $installation.Extensions 'AI.Assistant'
        New-Item -ItemType Directory -Path $destination -Force | Out-Null
        Copy-Item -Path (Join-Path $output '*') -Destination $destination -Recurse -Force
        $version = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $output 'AI.Assistant.dll')).FileVersion
        Register-Extension (Join-Path $installation.Extensions 'ExtensionsRegistry.xml') $destination $version
        Write-Host "Installed: $destination"
    }
    Write-Host 'Installation complete. Restart Altium Designer.'
} catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
