<#
.SYNOPSIS
    Dev loop: stop the running WacUI, build it, start it again in the background.

.DESCRIPTION
    Stop sequence: signals the named event Local\WacUI.Shutdown so WacUI exits
    cleanly (and restores the taskbar itself). If it is still running after the
    timeout, the process is killed and tools/restore-taskbar.ps1 is run.

    Start: Start-Process, so the terminal is never blocked.

.PARAMETER Stop
    Only stop WacUI, do not build or start.

.PARAMETER Configuration
    Build configuration (default Debug).

.PARAMETER AppArgs
    Extra command-line arguments passed to WacUI.exe.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools/run-dev.ps1
    powershell -ExecutionPolicy Bypass -File tools/run-dev.ps1 -Stop
#>
[CmdletBinding()]
param(
    [switch]$Stop,
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',
    [string[]]$AppArgs = @()
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repoRoot 'src\WacUI.App\WacUI.App.csproj'
$exe = Join-Path $repoRoot "src\WacUI.App\bin\$Configuration\net10.0-windows10.0.22621.0\WacUI.exe"
$logDir = Join-Path $env:LOCALAPPDATA 'WacUI\logs'
$shutdownEventName = 'Local\WacUI.Shutdown'
$gracefulTimeoutMs = 5000

function Stop-WacUI {
    $procs = @(Get-Process -Name 'WacUI' -ErrorAction SilentlyContinue)
    if ($procs.Count -eq 0) {
        Write-Host 'WacUI is not running.'
        return
    }

    $evt = $null
    if ([System.Threading.EventWaitHandle]::TryOpenExisting($shutdownEventName, [ref]$evt)) {
        Write-Host 'Requesting graceful shutdown...'
        $evt.Set() | Out-Null
        $evt.Dispose()
    } else {
        Write-Host 'Shutdown event not found; WacUI will be killed.'
    }

    $forced = $false
    foreach ($p in $procs) {
        if (-not $p.WaitForExit($gracefulTimeoutMs)) {
            Write-Warning "WacUI (PID $($p.Id)) did not exit in time, killing it."
            try { $p.Kill(); $p.WaitForExit(5000) | Out-Null } catch { }
            $forced = $true
        } else {
            Write-Host "WacUI (PID $($p.Id)) exited."
        }
    }

    if ($forced) {
        & (Join-Path $PSScriptRoot 'restore-taskbar.ps1')
    }
}

Stop-WacUI
if ($Stop) { return }

Write-Host "Building ($Configuration)..." -ForegroundColor Cyan
& dotnet build $project -c $Configuration -nologo -v minimal
if ($LASTEXITCODE -ne 0) {
    Write-Host 'Build failed, WacUI not started.' -ForegroundColor Red
    exit $LASTEXITCODE
}

if (-not (Test-Path $exe)) {
    Write-Host "Executable not found: $exe" -ForegroundColor Red
    exit 1
}

$startArgs = @{ FilePath = $exe; WorkingDirectory = (Split-Path -Parent $exe); PassThru = $true }
if ($AppArgs.Count -gt 0) { $startArgs.ArgumentList = $AppArgs }
$proc = Start-Process @startArgs

Write-Host "WacUI started (PID $($proc.Id))." -ForegroundColor Green
Write-Host "Logs: $logDir"
