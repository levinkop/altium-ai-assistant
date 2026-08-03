# Builds and deploys the AI.Assistant plugin for every Altium version.
#
# The plugin SOURCE is version-neutral, but the compiled DLL is per-version:
# AD17 ships UNSIGNED Altium.Dxp.* assemblies while AD18+ ship STRONG-NAMED ones
# (PublicKeyToken=51600b9dd346ed18). The CLR will not bind a strong-named reference
# to an unsigned assembly (or vice versa), so one binary cannot serve both.
# This script builds once per SDK and copies each build into the matching
# %ProgramData%\Altium\<install>\Extensions\AI.Assistant folder.
#
# Usage:
#   powershell -ExecutionPolicy Bypass -File deploy.ps1          # build + deploy all
#   powershell -ExecutionPolicy Bypass -File deploy.ps1 -Deploy  # deploy existing builds only
#
# Requirements: dotnet SDK (builds the .NET Framework 4.8 csproj). Altium Designer must
# be closed - a running instance locks the plugin DLL and the copy will fail.

param(
    [switch]$Deploy            # skip building, only copy existing __out__ outputs
)

$ErrorActionPreference = 'Stop'
$root    = Split-Path -Parent $MyInvocation.MyCommand.Path
$sln     = Join-Path $root 'AI.Assistant.sln'
$out     = Join-Path $root '__out__'
$stand   = Join-Path $out 'standalone'   # AD21+ build output
$ad17    = Join-Path $out 'ad17'         # AD17 build output

# Installs known on this machine. Edit as needed for new Altium versions.
$targets = @(
    # AD21+ install: strong-named Dxp -> default build
    @{
        Name = 'AD21'
        SdkPath = 'C:\Program Files\Altium\AD21\System'
        DeployDir = 'C:\ProgramData\Altium\AD21-AMF-Rezonit {BD235F88-4B99-480F-B98E-5C385B21F8B7}\Extensions\AI.Assistant'
        SourceDir = $stand
    },
    # AD17 install (registered twice as two instances, same Program Files):
    # unsigned Dxp -> AD17 SDK build, copied into BOTH instance folders.
    @{
        Name = 'AD17'
        SdkPath = 'C:\Program Files (x86)\Altium\AD17\System'
        DeployDir = @(
            'C:\ProgramData\Altium\Altium Designer {25C4045D-1C8E-4A76-811E-2460B0741343}\Extensions\AI.Assistant',
            'C:\ProgramData\Altium\Altium Designer {9F21F577-5DC0-4840-9607-7D259818881E}\Extensions\AI.Assistant'
        )
        SourceDir = $ad17
    }
)

$files = @('AI.Assistant.dll', 'AI.Assistant.ins', 'AI.Assistant.rcs', 'agents.json',
           'AltiumContext.md', 'system_prompt.md', 'AI.Assistant.dll.config', 'LICENSE')

function Copy-Newtonsoft([string]$destDir) {
    $njs = Join-Path $destDir 'Newtonsoft.Json.dll'
    if (-not (Test-Path $njs)) {
        Copy-Item -Path (Join-Path $root 'packages\Newtonsoft.Json.13.0.3\lib\net45\Newtonsoft.Json.dll') -Destination $njs -Force
    }
}

if (-not $Deploy) {
    foreach ($t in $targets) {
        $sdkArgs = @('build', "`"$sln`"", '-p:Configuration=Debug',
                     "-p:AltiumSDKPath=`"$($t.SdkPath)`"")
        if ($t.Name -eq 'AD17') {
            # separate output dir + skip PostBuildEvent so the AD17 build never
            # overwrites the AD21 deploy folder
            New-Item -ItemType Directory -Force -Path $ad17 | Out-Null
            $sdkArgs += '-p:OutputPath=' + $ad17
            $sdkArgs += '-p:PostBuildEvent='
        }
        Write-Host "== Building $($t.Name) ==" -ForegroundColor Cyan
        & dotnet $sdkArgs
        if ($LASTEXITCODE -ne 0) { throw "Build failed for $($t.Name)" }
    }
}

foreach ($t in $targets) {
    $dirs = @($t.DeployDir)
    foreach ($d in $dirs) {
        if (-not (Test-Path $d)) { Write-Host "SKIP (no folder): $d" -ForegroundColor Yellow; continue }
        Write-Host "== Deploying $($t.Name) -> $d ==" -ForegroundColor Cyan
        foreach ($f in $files) {
            $src = Join-Path $t.SourceDir $f
            if (Test-Path $src) { Copy-Item -Path $src -Destination (Join-Path $d $f) -Force }
        }
        Copy-Newtonsoft $d
    }
}

Write-Host 'Done. Restart Altium Designer so it picks up the new plugin DLL.'
