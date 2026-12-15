<#
.SYNOPSIS
    Captures the whole virtual desktop (all monitors) to a PNG file.

.DESCRIPTION
    The process is made per-monitor DPI aware BEFORE System.Drawing / WinForms are
    loaded, so coordinates are physical pixels and the capture is not cropped or
    scaled on high-DPI screens.

.PARAMETER Path
    Output file. Defaults to .\artifacts\screen.png (relative to the current directory).

.EXAMPLE
    powershell -File tools/screenshot.ps1
    powershell -File tools/screenshot.ps1 artifacts\topbar.png
#>
[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [string]$Path = '.\artifacts\screen.png'
)

$ErrorActionPreference = 'Stop'

if (-not ('WacUIShot.Dpi' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
namespace WacUIShot
{
    public static class Dpi
    {
        [DllImport("user32.dll")]
        public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")]
        public static extern int GetSystemMetrics(int nIndex);

        public static readonly IntPtr PER_MONITOR_AWARE_V2 = new IntPtr(-4);

        public static void MakeAware()
        {
            if (!SetProcessDpiAwarenessContext(PER_MONITOR_AWARE_V2))
                SetProcessDPIAware();
        }
    }
}
'@
}
# Fails harmlessly if awareness was already set for this process.
[WacUIShot.Dpi]::MakeAware() | Out-Null

Add-Type -AssemblyName System.Drawing

# Virtual screen metrics: SM_XVIRTUALSCREEN=76, SM_YVIRTUALSCREEN=77, SM_CXVIRTUALSCREEN=78, SM_CYVIRTUALSCREEN=79
$x = [WacUIShot.Dpi]::GetSystemMetrics(76)
$y = [WacUIShot.Dpi]::GetSystemMetrics(77)
$w = [WacUIShot.Dpi]::GetSystemMetrics(78)
$h = [WacUIShot.Dpi]::GetSystemMetrics(79)

$fullPath = [System.IO.Path]::GetFullPath((Join-Path (Get-Location) $Path))
$dir = Split-Path -Parent $fullPath
if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }

$bmp = New-Object System.Drawing.Bitmap $w, $h
try {
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.CopyFromScreen($x, $y, 0, 0, $bmp.Size, [System.Drawing.CopyPixelOperation]::SourceCopy)
    } finally { $g.Dispose() }
    $bmp.Save($fullPath, [System.Drawing.Imaging.ImageFormat]::Png)
} finally { $bmp.Dispose() }

Write-Host "Saved ${w}x${h} screenshot to $fullPath"
