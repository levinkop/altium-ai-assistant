<#
.SYNOPSIS
  Builds and registers AI Assistant for every installed Altium Designer build.
.DESCRIPTION
  Run from an elevated prompt with Altium Designer closed. -ListOnly prints the
  detected installations without building or installing anything.
#>
[CmdletBinding()]
param([switch]$ListOnly)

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
    $xml = New-Object System.Xml.XmlDocument
    $xml.PreserveWhitespace = $true
    $xml.Load($registryPath)
    $root = $xml.DocumentElement
    if (-not $root -or $root.Name -ne 'Extensions') { throw "Unexpected registry format: $registryPath" }
    $item = $null
    foreach ($candidate in $root.SelectNodes('Item')) {
        if ($candidate.GetAttribute('HRID') -eq 'AI Assistant') { $item = $candidate; break }
    }
    if (-not $item) {
        $item = $xml.CreateElement('Item')
        $item.SetAttribute('HRID', 'AI Assistant')
        $item.SetAttribute('Guid', $extensionId)
        [void]$root.AppendChild($item)
    }
    $values = [ordered]@{
        Path = $destination; Status = '0'; VaultGuid = ''; CreatedBy = 'AI Assistant'
        CategoryGuid = '793A1F67-0B22-4E01-A5DE-3176A1E8C60D'; CategoryName = ''
        ReadMe = ''; Help = ''; Title = 'AI Assistant'; Requirements = ''
        ShortDescription = 'AI assistant and MCP server for Altium Designer'
        LongDescription = ''; SmallImage = ''; LargeImage = ''; Version = $version
        VersionGuid = $extensionId; ReleasedDate = ''; ReleaseNotes = ''; DateInstalled = ''
    }
    foreach ($entry in $values.GetEnumerator()) {
        $node = $item.SelectSingleNode($entry.Key)
        if (-not $node) { $node = $xml.CreateElement($entry.Key); [void]$item.AppendChild($node) }
        $node.InnerText = $entry.Value
    }
    if (-not $item.SelectSingleNode('PlatformVersions')) {
        $platform = $xml.CreateElement('PlatformVersions')
        foreach ($pair in @(@('DXP','1.0.4.0'), @('EDP','10.0.4.0'), @('MaxDXP','0.0.0.0'), @('MaxEDP','0.0.0.0'))) {
            $node = $xml.CreateElement($pair[0]); $node.SetAttribute('BuildNumber', $pair[1]); [void]$platform.AppendChild($node)
        }
        [void]$item.AppendChild($platform)
    }
    $temp = $registryPath + '.ai-assistant.tmp'
    $backup = $registryPath + '.ai-assistant.bak'
    if (Test-Path -LiteralPath $backup) { throw "Backup already exists: $backup" }
    try { $xml.Save($temp); [IO.File]::Replace($temp, $registryPath, $backup) }
    finally { if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp -Force } }
    Remove-Item -LiteralPath $backup -Force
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
        foreach ($dll in $requiredSdk) {
            if (-not $installation.Sdk -or -not (Test-Path -LiteralPath (Join-Path $installation.Sdk $dll))) {
                throw "SDK assembly $dll not found for $($installation.Name): $($installation.Sdk)"
            }
        }
        if (-not (Test-Path -LiteralPath (Join-Path $installation.Extensions 'ExtensionsRegistry.xml'))) {
            throw "ExtensionsRegistry.xml not found for $($installation.Name). Start Altium once before installing."
        }
    }
    $stage = Join-Path (Join-Path $projectRoot '__out__') ('install-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $stage -Force | Out-Null
    for ($i = 0; $i -lt $installations.Count; $i++) {
        $installation = $installations[$i]
        $output = Join-Path $stage ([string]$i)
        Write-Host "Building for $($installation.Name)..."
        & dotnet build $solution -c Release -t:Rebuild "-p:AltiumSDKPath=$($installation.Sdk)" "-p:OutputPath=$output\" -nologo
        if ($LASTEXITCODE -ne 0) { throw "Build failed for $($installation.Name). No installations were changed." }
        if (-not (Test-Path -LiteralPath (Join-Path $output 'AI.Assistant.dll'))) { throw "Build output missing for $($installation.Name)." }
    }
    if (Get-Process -Name X2 -ErrorAction SilentlyContinue) { throw 'Altium Designer started during the build. Close it and run the installer again.' }
    for ($i = 0; $i -lt $installations.Count; $i++) {
        $installation = $installations[$i]
        $output = Join-Path $stage ([string]$i)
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
