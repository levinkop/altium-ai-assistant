<#
.SYNOPSIS
  Packages the current plugin output as a standalone .NET Framework installer.
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [string]$BuildOutput,
    [string]$InstallerOutput
)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
& (Join-Path $PSScriptRoot 'Test-InstallerRegistry.ps1')
if (-not $BuildOutput) { $BuildOutput = Join-Path $projectRoot "bin\$Configuration" }
if (-not $InstallerOutput) { $InstallerOutput = Join-Path $projectRoot 'Releases' }
$BuildOutput = [IO.Path]::GetFullPath($BuildOutput)
$InstallerOutput = [IO.Path]::GetFullPath($InstallerOutput)
$required = @('AI.Assistant.dll', 'AI.Assistant.dll.config', 'AI.Assistant.ins', 'AI.Assistant.rcs',
    'Newtonsoft.Json.dll', 'AltiumContext.md', 'system_prompt.md', 'concise_answers.md', 'LICENSE')
foreach ($file in $required + @('Skills')) {
    if (-not (Test-Path -LiteralPath (Join-Path $BuildOutput $file))) { throw "Package file missing: $file" }
}
$assembly = [Reflection.Assembly]::ReflectionOnlyLoadFrom((Join-Path $BuildOutput 'AI.Assistant.dll'))
$minimum = 0
foreach ($reference in $assembly.GetReferencedAssemblies()) {
    if ($reference.Name -like 'Altium.Dxp.*' -and $reference.GetPublicKeyToken().Length -gt 0) { $minimum = 18 }
}
$version = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $BuildOutput 'AI.Assistant.dll')).FileVersion
$compiler = Join-Path ([Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()) 'csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) { throw '.NET Framework C# compiler not found.' }
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$stage = Join-Path $projectRoot ('obj\Installer-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage -Force | Out-Null
try {
    $zipPath = Join-Path $stage 'payload.zip'
    $zip = [IO.Compression.ZipFile]::Open($zipPath, [IO.Compression.ZipArchiveMode]::Create)
    try {
        $files = @($required | ForEach-Object { Get-Item -LiteralPath (Join-Path $BuildOutput $_) })
        $files += @(Get-ChildItem -LiteralPath (Join-Path $BuildOutput 'Skills') -Filter '*.md' -File -Recurse)
        foreach ($file in $files) {
            $relative = $file.FullName.Substring($BuildOutput.TrimEnd('\').Length + 1).Replace('\', '/')
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, $relative)
        }
        $entry = $zip.CreateEntry('package.txt')
        $writer = New-Object IO.StreamWriter($entry.Open())
        try { $writer.WriteLine($version); $writer.WriteLine($minimum) } finally { $writer.Dispose() }
    } finally { $zip.Dispose() }
    $source = (Get-Content -LiteralPath (Join-Path $projectRoot 'Install\Setup.cs') -Raw).Replace('PACKAGE_VERSION', $version)
    $sourcePath = Join-Path $stage 'Setup.cs'
    [IO.File]::WriteAllText($sourcePath, $source)
    New-Item -ItemType Directory -Path $InstallerOutput -Force | Out-Null
    $exe = Join-Path $stage "AI.Assistant.Setup.$version.exe"
    & $compiler /nologo /target:winexe /platform:anycpu "/out:$exe" "/resource:$zipPath,Payload" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll /reference:System.Xml.Linq.dll $sourcePath (Join-Path $projectRoot 'Install\AltiumExtensionRegistry.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Installer compilation failed.' }
    $verificationLog = Join-Path $stage 'verification.log'
    $verification = Start-Process -FilePath $exe -ArgumentList @('/verify', ('"' + $verificationLog + '"')) -Wait -PassThru -WindowStyle Hidden
    if ($verification.ExitCode -ne 0) {
        $details = if (Test-Path -LiteralPath $verificationLog) { [IO.File]::ReadAllText($verificationLog) } else { "Exit code $($verification.ExitCode)" }
        throw "Installer payload verification failed: $details"
    }
    Copy-Item -LiteralPath $exe -Destination $InstallerOutput -Force
    Write-Host "Installer: $(Join-Path $InstallerOutput ([IO.Path]::GetFileName($exe)))"
} finally {
    # The stage is a unique child of this repository's obj directory.
    $expectedParent = [IO.Path]::GetFullPath((Join-Path $projectRoot 'obj')).TrimEnd('\')
    if ([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($stage)) -ne $expectedParent) { throw 'Invalid installer staging path.' }
    Remove-Item -LiteralPath $stage -Recurse -Force
}
