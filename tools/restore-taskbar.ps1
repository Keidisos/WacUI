<#
.SYNOPSIS
    Emergency restore: kills WacUI and brings the Windows taskbar back.

.DESCRIPTION
    Self-contained on purpose: it does not load or depend on any WacUI code, so it
    works even if WacUI crashed or its binaries are broken.

    1. Kills every WacUI process.
    2. Shows Shell_TrayWnd and every Shell_SecondaryTrayWnd (multi-monitor).
    3. Restores the taskbar auto-hide state saved by WacUI in
       HKCU\Software\WacUI (value TaskbarInitialAutoHide). If no state was saved,
       WacUI never changed it and the auto-hide setting is left untouched.

    Can be run from Task Manager > Run new task:
        powershell -ExecutionPolicy Bypass -File C:\dev\WacUI\tools\restore-taskbar.ps1

.PARAMETER RestartExplorer
    Last resort: also restarts explorer.exe. Only when explicitly requested.
#>
[CmdletBinding()]
param(
    [switch]$RestartExplorer
)

$ErrorActionPreference = 'Continue'

Write-Host '== WacUI restore-taskbar ==' -ForegroundColor Cyan

# 1. Kill WacUI ---------------------------------------------------------------
$procs = @(Get-Process -Name 'WacUI' -ErrorAction SilentlyContinue)
if ($procs.Count -gt 0) {
    foreach ($p in $procs) {
        Write-Host "Killing WacUI (PID $($p.Id))"
        try { $p.Kill(); $p.WaitForExit(5000) | Out-Null } catch { Write-Warning $_.Exception.Message }
    }
} else {
    Write-Host 'WacUI is not running.'
}

# 2. Native helpers -----------------------------------------------------------
if (-not ('WacUIRestore.Native' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace WacUIRestore
{
    public static class Native
    {
        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int left, top, right, bottom; }

        [StructLayout(LayoutKind.Sequential)]
        public struct APPBARDATA
        {
            public int cbSize;
            public IntPtr hWnd;
            public uint uCallbackMessage;
            public uint uEdge;
            public RECT rc;
            public IntPtr lParam;
        }

        [DllImport("shell32.dll")]
        public static extern UIntPtr SHAppBarMessage(uint dwMessage, ref APPBARDATA pData);

        public const uint ABM_GETSTATE = 0x4;
        public const uint ABM_SETSTATE = 0xA;
        public const int ABS_AUTOHIDE = 0x1;
        public const int ABS_ALWAYSONTOP = 0x2;
        public const int SW_SHOW = 5;

        public static List<IntPtr> FindTaskbars()
        {
            var result = new List<IntPtr>();
            EnumWindows((h, l) =>
            {
                var sb = new StringBuilder(256);
                GetClassName(h, sb, sb.Capacity);
                var cls = sb.ToString();
                if (cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd")
                    result.Add(h);
                return true;
            }, IntPtr.Zero);
            return result;
        }

        public static int GetState(IntPtr tray)
        {
            var abd = new APPBARDATA { cbSize = Marshal.SizeOf(typeof(APPBARDATA)), hWnd = tray };
            return (int)SHAppBarMessage(ABM_GETSTATE, ref abd).ToUInt32();
        }

        public static void SetState(IntPtr tray, int state)
        {
            var abd = new APPBARDATA { cbSize = Marshal.SizeOf(typeof(APPBARDATA)), hWnd = tray, lParam = (IntPtr)state };
            SHAppBarMessage(ABM_SETSTATE, ref abd);
        }
    }
}
'@
}

# 3. Restore auto-hide state --------------------------------------------------
# WacUI saves the user's original state before ever changing it. If nothing was
# saved, WacUI never touched auto-hide, so the user's own setting is left alone.
$autoHide = $null
try {
    $saved = Get-ItemProperty -Path 'HKCU:\Software\WacUI' -Name 'TaskbarInitialAutoHide' -ErrorAction Stop
    $autoHide = [int]$saved.TaskbarInitialAutoHide -ne 0
    Write-Host "Saved initial auto-hide state: $autoHide"
} catch {
    Write-Host 'No saved taskbar state: auto-hide setting left unchanged.'
}

$primary = [WacUIRestore.Native]::FindWindow('Shell_TrayWnd', $null)
if ($primary -eq [IntPtr]::Zero) {
    Write-Warning 'Shell_TrayWnd not found (is explorer.exe running?). Try -RestartExplorer.'
} elseif ($null -ne $autoHide) {
    $desired = if ($autoHide) { [WacUIRestore.Native]::ABS_AUTOHIDE } else { [WacUIRestore.Native]::ABS_ALWAYSONTOP }
    $current = [WacUIRestore.Native]::GetState($primary)
    if ($current -ne $desired) {
        Write-Host "Setting taskbar state $current -> $desired"
        [WacUIRestore.Native]::SetState($primary, $desired)
    }
    # The user's setting is back: forget it, as WacUI does after a normal restore.
    Remove-ItemProperty -Path 'HKCU:\Software\WacUI' -Name 'TaskbarInitialAutoHide' -ErrorAction SilentlyContinue
}

# 4. Show every taskbar window --------------------------------------------------
$bars = [WacUIRestore.Native]::FindTaskbars()
foreach ($h in $bars) {
    [WacUIRestore.Native]::ShowWindow($h, [WacUIRestore.Native]::SW_SHOW) | Out-Null
}
Write-Host "Shown $($bars.Count) taskbar window(s)."

# 5. Optional: restart Explorer -----------------------------------------------
if ($RestartExplorer) {
    Write-Host 'Restarting explorer.exe...' -ForegroundColor Yellow
    Get-Process -Name 'explorer' -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Seconds 2
    if (-not (Get-Process -Name 'explorer' -ErrorAction SilentlyContinue)) {
        Start-Process 'explorer.exe'
    }
}

Write-Host 'Done.' -ForegroundColor Green
