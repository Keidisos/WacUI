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
    powershell -ExecutionPolicy Bypass -File tools/screenshot.ps1
    powershell -ExecutionPolicy Bypass -File tools/screenshot.ps1 artifacts\topbar.png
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
        [DllImport("user32.dll")]
        public static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")]
        public static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
        [DllImport("gdi32.dll")]
        public static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);

        // SRCCOPY | CAPTUREBLT: without CAPTUREBLT, layered windows (WacUI Dock) may show a stale frame.
        public static void Capture(IntPtr target, int x, int y, int w, int h)
        {
            IntPtr screen = GetDC(IntPtr.Zero);
            try { BitBlt(target, 0, 0, w, h, screen, x, y, 0x00CC0020 | 0x40000000); }
            finally { ReleaseDC(IntPtr.Zero, screen); }
        }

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

$fullPath = if ([System.IO.Path]::IsPathRooted($Path)) { $Path } else { [System.IO.Path]::GetFullPath((Join-Path (Get-Location) $Path)) }
$dir = Split-Path -Parent $fullPath
if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }

$bmp = New-Object System.Drawing.Bitmap $w, $h
try {
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $hdc = $g.GetHdc()
        try { [WacUIShot.Dpi]::Capture($hdc, $x, $y, $w, $h) } finally { $g.ReleaseHdc($hdc) }
    } finally { $g.Dispose() }
    $bmp.Save($fullPath, [System.Drawing.Imaging.ImageFormat]::Png)
} finally { $bmp.Dispose() }

Write-Host "Saved ${w}x${h} screenshot to $fullPath"
