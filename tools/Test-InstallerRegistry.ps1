<#
.SYNOPSIS
  Tests lossless Altium registry edits using temporary fixtures and read-only copies.
#>
[CmdletBinding()]
param([string[]]$RegistryPaths = @())
$ErrorActionPreference = 'Stop'
Add-Type -Path (Join-Path $PSScriptRoot '..\Install\AltiumExtensionRegistry.cs') -ReferencedAssemblies System.Xml.Linq, System.Xml, System.Core
$testRoot = Join-Path ([IO.Path]::GetTempPath()) ('AI.Assistant.Registry.Tests-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $testRoot | Out-Null
$script:checks = 0
function Assert-Bytes([byte[]]$expected, [byte[]]$actual, [string]$message) {
    if ([Convert]::ToBase64String($expected) -cne [Convert]::ToBase64String($actual)) { throw $message }
    $script:checks++
}
function Test-Fixture([byte[]]$bytes, [bool]$reject = $false, [bool]$exactRoundTrip = $true) {
    $directory = Join-Path $testRoot ([guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $directory | Out-Null
    $path = Join-Path $directory 'ExtensionsRegistry.xml'
    $destination = Join-Path $directory 'AI.Assistant'
    [IO.File]::WriteAllBytes($path, $bytes)
    if ($reject) {
        $failed = $false
        try { [AI.Assistant.Setup.AltiumExtensionRegistry]::Update($path, $destination, '1.2.3.4', $false) }
        catch { $failed = $true }
        if (-not $failed) { throw 'Invalid XML was accepted.' }
        Assert-Bytes $bytes ([IO.File]::ReadAllBytes($path)) 'Rejected input was modified.'
        return
    }
    [AI.Assistant.Setup.AltiumExtensionRegistry]::Update($path, $destination, '1.2.3.4', $false)
    $backup = @(Get-ChildItem -LiteralPath $directory -Filter '*.bak')
    if ($backup.Count -ne 1) { throw 'Original backup missing.' }
    Assert-Bytes $bytes ([IO.File]::ReadAllBytes($backup[0].FullName)) 'Backup differs from original.'
    [AI.Assistant.Setup.AltiumExtensionRegistry]::Update($path, $destination, '2.0.0.0', $false)
    $xml = New-Object Xml.XmlDocument
    $xml.Load($path)
    if ($xml.SelectNodes('/Extensions/Item[@HRID="AI Assistant"]').Count -ne 1 -or
        $xml.SelectSingleNode('/Extensions/Item[@HRID="AI Assistant"]/Version').InnerText -ne '2.0.0.0') { throw 'Update failed.' }
    $beforeWrongRemove = [IO.File]::ReadAllBytes($path)
    [AI.Assistant.Setup.AltiumExtensionRegistry]::Update($path, ($destination + '-other'), '2.0.0.0', $true)
    Assert-Bytes $beforeWrongRemove ([IO.File]::ReadAllBytes($path)) 'Removal changed another installation.'
    [AI.Assistant.Setup.AltiumExtensionRegistry]::Update($path, $destination, '2.0.0.0', $true)
    if ($exactRoundTrip) { Assert-Bytes $bytes ([IO.File]::ReadAllBytes($path)) 'Unrelated bytes, BOM, encoding or formatting changed.' }
    [AI.Assistant.Setup.AltiumExtensionRegistry]::Validate($path)
}
try {
    $encodings = @(
        (New-Object Text.UTF8Encoding($false, $true)), (New-Object Text.UTF8Encoding($true, $true)),
        (New-Object Text.UnicodeEncoding($false, $true, $true)), (New-Object Text.UnicodeEncoding($false, $false, $true)),
        (New-Object Text.UnicodeEncoding($true, $true, $true)), (New-Object Text.UnicodeEncoding($true, $false, $true)),
        (New-Object Text.UTF32Encoding($false, $true, $true)), (New-Object Text.UTF32Encoding($true, $true, $true)),
        [Text.Encoding]::GetEncoding(1251), [Text.Encoding]::GetEncoding(1252)
    )
    foreach ($encoding in $encodings) {
        $character = if ($encoding.CodePage -eq 1251) { [char]0x0416 } else { [char]0x00e9 }
        $header = '<?xml version="1.0" encoding="' + $encoding.WebName + '"?>'
        foreach ($newline in @("`r`n", "`n", "`r")) {
            $body = $header + $newline + '<!--keep--><Extensions marker=''a > b''>' + $newline +
                ' <Item HRID=''Other'' custom=''keep''><Path>' + $character + '</Path><![CDATA[</Item>]]><!-- > --><?keep data?></Item>' +
                $newline + '</Extensions><!--tail-->' + $newline
            Test-Fixture ([byte[]]($encoding.GetPreamble() + $encoding.GetBytes($body)))
        }
        $empty = $header + '<Extensions />'
        Test-Fixture ([byte[]]($encoding.GetPreamble() + $encoding.GetBytes($empty))) $false $false
    }
    foreach ($invalid in @('<Extensions><Item></Extensions>', '<Wrong/>',
        '<Extensions><Item HRID="AI Assistant"/><Item HRID="AI Assistant"/></Extensions>',
        '<!DOCTYPE Extensions [<!ENTITY x "test">]><Extensions>&x;</Extensions>')) {
        Test-Fixture ([Text.Encoding]::UTF8.GetBytes($invalid)) $true
    }
    Test-Fixture ([byte[]](0xff, 0xfe, 0x3c)) $true
    foreach ($sourcePath in $RegistryPaths) {
        $bytes = [IO.File]::ReadAllBytes($sourcePath)
        $xml = New-Object Xml.XmlDocument
        $xml.Load($sourcePath)
        $hasItem = $null -ne $xml.SelectSingleNode('/Extensions/Item[@HRID="AI Assistant"]')
        Test-Fixture $bytes $false (-not $hasItem -and -not $xml.DocumentElement.IsEmpty)
        Assert-Bytes $bytes ([IO.File]::ReadAllBytes($sourcePath)) 'Real Altium registry was modified.'
    }
    Write-Host "Passed $script:checks byte-preservation checks across 10 encodings/BOM variants, XML layouts, invalid inputs and registry copies."
} finally {
    $resolved = [IO.Path]::GetFullPath($testRoot)
    $expectedParent = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
    if ([IO.Path]::GetDirectoryName($resolved) -ne $expectedParent) { throw 'Invalid test cleanup path.' }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
