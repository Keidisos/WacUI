<#
.SYNOPSIS
    Builds WacUI-Setup.exe: publishes WacUI as one self-contained WacUI.exe, then compiles
    installer/WacUI.iss with Inno Setup.

.PARAMETER Version
    Version of the package (e.g. 1.0.0). Default: <Version> in Directory.Build.props.

.PARAMETER Iscc
    Path to ISCC.exe. Default: Inno Setup 6 installed per user or for all users.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools/build-installer.ps1
    powershell -ExecutionPolicy Bypass -File tools/build-installer.ps1 -Version 1.0.0
#>
[CmdletBinding()]
param(
    [string]$Version,
    [string]$Iscc
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$publishDir = Join-Path $repoRoot 'publish\win-x64'
$outputDir = Join-Path $repoRoot 'publish'

if (-not $Version) {
    [xml]$props = Get-Content (Join-Path $repoRoot 'Directory.Build.props')
    $Version = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
}
if ($Version -notmatch '^\d+\.\d+\.\d+$') {
    throw "Version '$Version' is not of the form 1.2.3."
}

if (-not $Iscc) {
    $Iscc = @(
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe')
    ) | Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $Iscc -or -not (Test-Path $Iscc)) {
    throw 'ISCC.exe (Inno Setup 6) not found: install it or pass -Iscc.'
}

Write-Host "Publishing WacUI $Version..."
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
dotnet publish (Join-Path $repoRoot 'src\WacUI.App\WacUI.App.csproj') `
    -c Release -r win-x64 --self-contained `
    -p:PublishSingleFile=true -p:Version=$Version `
    -o $publishDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)." }

$extra = Get-ChildItem $publishDir | Where-Object Name -ne 'WacUI.exe'
if ($extra) {
    throw "Unexpected files beside WacUI.exe: $($extra.Name -join ', ')"
}

Write-Host 'Compiling the installer...'
& $Iscc /Qp "/DAppVersion=$Version" "/DSourceDir=$publishDir" "/DOutputDir=$outputDir" (Join-Path $repoRoot 'installer\WacUI.iss')
if ($LASTEXITCODE -ne 0) { throw "ISCC failed ($LASTEXITCODE)." }

$setup = Get-Item (Join-Path $outputDir 'WacUI-Setup.exe')
Write-Host ("{0} ({1:N1} MB)" -f $setup.FullName, ($setup.Length / 1MB))
