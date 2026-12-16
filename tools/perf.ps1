<#
.SYNOPSIS
    Measures the running WacUI: memory, CPU, handles and GUI objects over a period.

.DESCRIPTION
    Samples the WacUI process once per interval and prints the average and peak values:
    CPU (percentage of the whole machine), working set, private bytes, threads, handles,
    and USER / GDI objects. Leave the mouse still to measure WacUI at rest.
    Targets (phase 5): RAM under 150 MB, CPU at rest close to 0 %.

.PARAMETER Seconds
    Measuring time (default 30).

.PARAMETER Interval
    Seconds between two samples (default 1).

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools/perf.ps1
    powershell -ExecutionPolicy Bypass -File tools/perf.ps1 -Seconds 60
#>
[CmdletBinding()]
param(
    [int]$Seconds = 30,
    [double]$Interval = 1
)

$ErrorActionPreference = 'Stop'

Add-Type -Namespace WacUIPerf -Name Native -MemberDefinition @'
[DllImport("user32.dll")] public static extern uint GetGuiResources(System.IntPtr hProcess, uint uiFlags);
'@

$process = Get-Process -Name WacUI -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $process) {
    Write-Error 'WacUI is not running (start it with tools/run-dev.ps1).'
}

$cores = [Environment]::ProcessorCount
$samples = New-Object System.Collections.Generic.List[object]
$lastCpu = $process.TotalProcessorTime
$lastTime = [DateTime]::UtcNow
$end = $lastTime.AddSeconds($Seconds)

Write-Host ("Measuring WacUI (PID {0}) for {1} s, {2} logical processors. Keep the mouse still for a rest measure." -f $process.Id, $Seconds, $cores)
while ([DateTime]::UtcNow -lt $end) {
    Start-Sleep -Milliseconds ([int]($Interval * 1000))
    $process.Refresh()
    if ($process.HasExited) {
        Write-Error 'WacUI exited during the measure.'
    }

    $now = [DateTime]::UtcNow
    $cpu = $process.TotalProcessorTime
    $cpuPercent = ($cpu - $lastCpu).TotalMilliseconds / ($now - $lastTime).TotalMilliseconds / $cores * 100
    $lastCpu = $cpu
    $lastTime = $now

    $samples.Add([pscustomobject]@{
        Cpu        = $cpuPercent
        WorkingSet = $process.WorkingSet64 / 1MB
        Private    = $process.PrivateMemorySize64 / 1MB
        Threads    = $process.Threads.Count
        Handles    = $process.HandleCount
        User       = [WacUIPerf.Native]::GetGuiResources($process.Handle, 1)
        Gdi        = [WacUIPerf.Native]::GetGuiResources($process.Handle, 0)
    })
}

function Show-Row($name, $values, $format, $unit) {
    $stats = $values | Measure-Object -Average -Maximum
    '{0,-16} avg {1,10} {3,-3}  max {2,10} {3}' -f $name, ($format -f $stats.Average), ($format -f $stats.Maximum), $unit
}

''
Show-Row 'CPU'           ($samples | ForEach-Object Cpu)        '{0:N2}' '%'
Show-Row 'Working set'   ($samples | ForEach-Object WorkingSet) '{0:N1}' 'MB'
Show-Row 'Private bytes' ($samples | ForEach-Object Private)    '{0:N1}' 'MB'
Show-Row 'Threads'       ($samples | ForEach-Object Threads)    '{0:N0}' ''
Show-Row 'Handles'       ($samples | ForEach-Object Handles)    '{0:N0}' ''
Show-Row 'USER objects'  ($samples | ForEach-Object User)       '{0:N0}' ''
Show-Row 'GDI objects'   ($samples | ForEach-Object Gdi)        '{0:N0}' ''
