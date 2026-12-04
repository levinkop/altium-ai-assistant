param(
    [string]$BuildOutput = 'bin\Release',
    [string]$SdkPath = 'SDK\Current'
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
$outputPath = [IO.Path]::GetFullPath((Join-Path $repoRoot $BuildOutput))
$sdkDirectory = [IO.Path]::GetFullPath((Join-Path $repoRoot $SdkPath))
$sdkAssembly = Join-Path $sdkDirectory 'Altium.SDK.Interfaces.dll'
$pluginAssembly = Join-Path $outputPath 'AI.Assistant.dll'
foreach ($path in @($sdkAssembly, (Join-Path $outputPath 'Newtonsoft.Json.dll'), $pluginAssembly)) {
    if (!(Test-Path -LiteralPath $path)) { throw "Build the solution first; missing $path" }
    [void][Reflection.Assembly]::LoadFrom($path)
}

# Register the real tool schemas without invoking tool handlers or starting Altium.
$catalog = [AI.Assistant.MCPToolRegistry]::GetAllTools()
$skillFiles = @(Get-ChildItem -LiteralPath (Join-Path $repoRoot 'assets\Skills') -Filter '*.md' -File -Recurse)
$skillIds = @($skillFiles.BaseName)
$parameterNames = @('center_x_mm', 'center_y_mm', 'x_mm', 'y_mm', 'dry_run')
$problems = [Collections.Generic.List[string]]::new()
$duplicates = @($skillIds | Group-Object | Where-Object Count -gt 1)
foreach ($duplicate in $duplicates) { $problems.Add("Duplicate skill id: $($duplicate.Name)") }
$scan = [AI.Assistant.AgentSkills].GetMethod('ScanDirectory', [Reflection.BindingFlags]'Static,NonPublic')
$deployedSkills = @($scan.Invoke($null, [object[]]@([string](Join-Path $outputPath 'Skills'))))
foreach ($id in $skillIds) {
    $deployed = @($deployedSkills | Where-Object { $_.Id -eq $id })
    if ($deployed.Count -ne 1) { $problems.Add("Packaged skill missing or duplicated: $id") }
}
$references = 0
foreach ($file in $skillFiles) {
    $body = [IO.File]::ReadAllText($file.FullName)
    if ($body -notmatch '(?m)^# .+' -or $body -notmatch '(?m)^description: .+') {
        $problems.Add("$($file.Name): missing title or description")
    }
    foreach ($match in [regex]::Matches($body, '(?m)^requires:\s*([^\r\n]+)')) {
        foreach ($id in ($match.Groups[1].Value -split '[,;]')) {
            if ($id.Trim() -notin $skillIds) { $problems.Add("$($file.Name): unknown required skill $id") }
        }
    }
    foreach ($match in [regex]::Matches($body, '`([a-z][a-z0-9]*(?:_[a-z0-9]+)+)(?=[`( ])')) {
        $name = $match.Groups[1].Value
        if ($name -in $parameterNames) { continue }
        $references++
        if ($name -notin $catalog.Name) { $problems.Add("$($file.Name): undocumented tool $name") }
    }
    foreach ($match in [regex]::Matches($body, '(?m)^tools:\s*([^\r\n]+)')) {
        foreach ($name in $match.Groups[1].Value.Split(',')) {
            if ($name.Trim() -notin $catalog.Name) { $problems.Add("$($file.Name): unknown tools metadata $name") }
        }
    }
    foreach ($match in [regex]::Matches($body, '`([a-z][a-z0-9_]+)\(([^`]+)\)`')) {
        $tool = $catalog | Where-Object Name -eq $match.Groups[1].Value
        if (!$tool) { continue }
        # Ignore assignments inside string values, e.g. cmdParams="Action=Redraw".
        $arguments = [regex]::Replace($match.Groups[2].Value, '"[^"\r\n]*"|''[^''\r\n]*''', '""')
        foreach ($arg in [regex]::Matches($arguments, '\b([a-zA-Z_][a-zA-Z0-9_]*)\s*=')) {
            if ($null -eq $tool.InputSchema['properties'][$arg.Groups[1].Value]) {
                $problems.Add("$($file.Name): $($tool.Name) has no parameter $($arg.Groups[1].Value)")
            }
        }
    }
}
if ($problems.Count) { throw ($problems -join [Environment]::NewLine) }
Add-Type -Path (Join-Path $repoRoot 'tests\AgentContracts\AgentContractTests.cs') -ReferencedAssemblies @(
    $sdkAssembly, $pluginAssembly, 'System.Core.dll')
$checks = [AgentContractTests]::Run()
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, System.Xaml
Add-Type -Path (Join-Path $repoRoot 'tests\AgentContracts\AttachmentContractTests.cs') -ReferencedAssemblies @(
    $pluginAssembly, (Join-Path $outputPath 'Newtonsoft.Json.dll'), 'System.Core.dll',
    'System.IO.Compression.dll', [Windows.Window].Assembly.Location, [Windows.Media.Imaging.BitmapSource].Assembly.Location,
    [Windows.DependencyObject].Assembly.Location, 'System.Xaml.dll', 'System.Xml.dll')
$checks += [AttachmentContractTests]::Run()
$view = [Windows.Markup.XamlReader]::Parse([IO.File]::ReadAllText((Join-Path $repoRoot 'src\UI\AIAssistantControl.xaml')))
$settingsView = [Windows.Markup.XamlReader]::Parse([IO.File]::ReadAllText((Join-Path $repoRoot 'src\Agent\AgentSettingsForm.xaml')))
if ($null -eq $settingsView.FindName('_repositoryButton') -or $null -eq $settingsView.FindName('_versionLabel')) {
    throw 'Settings view is missing the repository button or plugin version.'
}
$templateKey = New-Object Windows.DataTemplateKey([AI.Assistant.Controls.ViewModels.ReasoningSection])
$presenter = New-Object Windows.Controls.ContentControl
$presenter.Resources = $view.Resources
$presenter.ContentTemplate = $view.Resources[$templateKey]
$reasoning = New-Object AI.Assistant.Controls.ViewModels.ReasoningSection
$presenter.Content = $reasoning
$reasoning.IsRunning = $true
$presenter.Measure((New-Object Windows.Size(700,500)))
$presenter.Arrange((New-Object Windows.Rect(0,0,700,500)))
$presenter.UpdateLayout()
$reasoning.IsRunning = $false
$presenter.UpdateLayout()
Write-Output 'PASS: runtime XAML parsing and reasoning template activation/deactivation.'
Write-Output "PASS: $($skillFiles.Count) skills, $references tool references, $($catalog.Count) registered tools, $checks regression checks."
Write-Output 'Host-free checks do not validate Altium editor behavior, connectivity, DRC or version compatibility.'
