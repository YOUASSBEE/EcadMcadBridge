#Requires -Version 5.1
[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [string]$OutputRoot = (Join-Path (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)) 'artifacts\EcadMcadBridge'),
    [string]$InstallationId = [guid]::NewGuid().ToString('D'),
    [switch]$Force,
    [switch]$Verify
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$altiumOut = Join-Path $repo "src\EcadMcadBridge.Altium\bin\$Configuration\net10.0-windows"
$smokeOut = Join-Path $repo "tools\EcadMcadBridge.SolidWorks.Smoke\bin\$Configuration\net10.0-windows"
$altiumDll = Join-Path $altiumOut 'EcadMcadBridge.dll'
$smokeExe = Join-Path $smokeOut 'EcadMcadBridge.SolidWorks.Smoke.exe'

foreach ($required in @($altiumDll, $smokeExe)) {
    if (-not (Test-Path -LiteralPath $required -PathType Leaf)) {
        throw "Build output is missing: $required. Run dotnet build -c $Configuration first."
    }
}

if (Test-Path -LiteralPath $OutputRoot) {
    if (-not $Force) {
        throw "Output root already exists: $OutputRoot. Use -Force to replace the deployment artifact."
    }

    Remove-Item -LiteralPath $OutputRoot -Recurse -Force
}

$extension = Join-Path $OutputRoot 'Extensions\EcadMcadBridge'
$tools = Join-Path $OutputRoot 'Tools\EcadMcadBridge.SolidWorks.Smoke'
$manifests = Join-Path $OutputRoot 'manifests'
New-Item -ItemType Directory -Force -Path $extension, $tools, $manifests | Out-Null

# Add-in: managed files and the Altium installation descriptors only.
foreach ($name in @('EcadMcadBridge.dll', 'EcadMcadBridge.Core.dll', 'EcadMcadBridge.deps.json')) {
    Copy-Item -LiteralPath (Join-Path $altiumOut $name) -Destination $extension -Force
}
$installation = Join-Path $altiumOut 'Installation'
if (Test-Path -LiteralPath $installation) {
    Copy-Item -Path (Join-Path $installation '*') -Destination $extension -Force
}

# CLI: every runtime dependency produced by the build, excluding symbols.
Copy-Item -Path (Join-Path $smokeOut '*') -Destination $tools -Recurse -Force
Get-ChildItem -LiteralPath $tools -Filter '*.pdb' -File -ErrorAction SilentlyContinue |
    Remove-Item -Force

function Get-ProductVersion([string]$path) {
    $raw = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($path).FileVersion
    if ([string]::IsNullOrWhiteSpace($raw)) {
        throw "No file version on $path"
    }

    $parts = $raw.Split('.')
    while ($parts.Count -lt 3) { $parts += '0' }
    return ($parts[0..2] -join '.')
}

$addinVersion = Get-ProductVersion $altiumDll
$cliVersion = Get-ProductVersion $smokeExe
$productVersion = $addinVersion
$cliRelativePath = 'Tools/EcadMcadBridge.SolidWorks.Smoke/EcadMcadBridge.SolidWorks.Smoke.exe'
$minimumSupportedCliVersion = $cliVersion
$supportedAltiumVersionRange = '26.0-26.99'
$schemaVersion = 1
$installationId = $InstallationId.ToLowerInvariant()

$canonical = @(
    "$schemaVersion",
    $productVersion,
    $addinVersion,
    $cliVersion,
    $cliRelativePath,
    $minimumSupportedCliVersion,
    $supportedAltiumVersionRange,
    $installationId
) -join "`n"
$sha = [System.Security.Cryptography.SHA256]::Create()
try {
    $fingerprint = ([System.BitConverter]::ToString(
        $sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($canonical))) -replace '-', '').ToLowerInvariant()
}
finally {
    $sha.Dispose()
}

$manifest = [ordered]@{
    schemaVersion              = $schemaVersion
    productVersion             = $productVersion
    addinVersion               = $addinVersion
    cliVersion                 = $cliVersion
    cliRelativePath            = $cliRelativePath
    minimumSupportedCliVersion = $minimumSupportedCliVersion
    supportedAltiumVersionRange = $supportedAltiumVersionRange
    installationId             = $installationId
    manifestFingerprint        = $fingerprint
}
$manifestPath = Join-Path $manifests 'bridge-installation.json'
$manifest | ConvertTo-Json | Set-Content -LiteralPath $manifestPath -Encoding utf8

$installText = @"
# ECAD-MCAD Bridge deployment

This folder is a self-contained installation artifact. It does not depend on a Git
repository or the current working directory.

    Extensions/EcadMcadBridge/     Altium Add-in (dll, deps, .ins, .rcs)
    Tools/EcadMcadBridge.SolidWorks.Smoke/   CLI and runtime dependencies
    manifests/bridge-installation.json       Versioned installation contract

## Install

1. Close Altium Designer (the Add-in cannot be replaced in a running process).
2. Copy `Extensions/EcadMcadBridge` into the Altium extensions directory.
3. Copy `Tools` and `manifests` into the same `Extensions/EcadMcadBridge` folder (recommended),
   or into the installation root that contains `Extensions`.
4. Start Altium Designer and open a PCB. The panel resolves the CLI from
   `manifests/bridge-installation.json` (then the documented `Tools` fallback).
5. No `ECAD_MCAD_BRIDGE_CLI` or `ui-settings.json` edit is required.

## Update

Replace `Extensions/EcadMcadBridge`, `Tools` and `manifests` as a set. Never replace
`%LOCALAPPDATA%\EcadMcadBridge\ui-settings.json`; user settings are preserved.

## Uninstall

Remove the installed `Extensions/EcadMcadBridge`, `Tools/EcadMcadBridge.SolidWorks.Smoke`
and `manifests/bridge-installation.json`. The user settings file may be kept or removed
separately by the operator; this script never deletes it.

## CLI override

The panel also accepts an absolute CLI path in its settings. An invalid explicit
override is reported and is never silently replaced by the manifest or fallback.
"@
Set-Content -LiteralPath (Join-Path $OutputRoot 'INSTALL.md') -Value $installText -Encoding utf8

if ($Verify) {
    $output = & $smokeExe --version 2>&1
    if ($LASTEXITCODE -ne 0) {
        throw "CLI --version failed with exit code $LASTEXITCODE"
    }

    $versionLine = $output | Where-Object { $_ -match '^productVersion=' } | Select-Object -First 1
    if ($versionLine -ne "productVersion=$cliVersion") {
        throw "CLI version probe reported '$versionLine', expected productVersion=$cliVersion"
    }
}

Write-Host "Deployment artifact: $OutputRoot"
Write-Host "Add-in: $addinVersion"
Write-Host "CLI:    $cliVersion"
Write-Host "Manifest: $manifestPath"
