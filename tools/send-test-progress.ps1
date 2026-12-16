<#
.SYNOPSIS
    Shows a small window whose taskbar button gets a progress bar and an overlay icon (to try
    the Dock's badges).

.DESCRIPTION
    Opens a "WacUI test progress" window and drives its taskbar button with the documented
    ITaskbarList3 API, like a download or a file copy would: a progress from 0 to 100 %, then a
    paused, an error and an indeterminate state, with an overlay icon part of the time. The
    window belongs to Windows PowerShell, so it shows in the Dock as Windows PowerShell. It
    closes by itself at the end (or close it at any time).

.PARAMETER Seconds
    Duration of the 0 to 100 % progress (default 8).

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools/send-test-progress.ps1
#>
param(
    [int]$Seconds = 8
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

namespace WacUITest
{
    [ComImport, Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ITaskbarList3
    {
        [PreserveSig] int HrInit();
        [PreserveSig] int AddTab(IntPtr hwnd);
        [PreserveSig] int DeleteTab(IntPtr hwnd);
        [PreserveSig] int ActivateTab(IntPtr hwnd);
        [PreserveSig] int SetActiveAlt(IntPtr hwnd);
        [PreserveSig] int MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
        [PreserveSig] int SetProgressValue(IntPtr hwnd, ulong completed, ulong total);
        [PreserveSig] int SetProgressState(IntPtr hwnd, int flags);
        [PreserveSig] int RegisterTab(IntPtr tab, IntPtr mdi);
        [PreserveSig] int UnregisterTab(IntPtr tab);
        [PreserveSig] int SetTabOrder(IntPtr tab, IntPtr insertBefore);
        [PreserveSig] int SetTabActive(IntPtr tab, IntPtr mdi, uint reserved);
        [PreserveSig] int ThumbBarAddButtons(IntPtr hwnd, uint count, IntPtr buttons);
        [PreserveSig] int ThumbBarUpdateButtons(IntPtr hwnd, uint count, IntPtr buttons);
        [PreserveSig] int ThumbBarSetImageList(IntPtr hwnd, IntPtr imageList);
        [PreserveSig] int SetOverlayIcon(IntPtr hwnd, IntPtr icon, [MarshalAs(UnmanagedType.LPWStr)] string description);
    }

    [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090"), ClassInterface(ClassInterfaceType.None)]
    public class TaskbarList { }

    // PowerShell calls COM objects late-bound: the calls go through these.
    public static class Taskbar
    {
        private static ITaskbarList3 s_list;

        private static ITaskbarList3 List
        {
            get
            {
                if (s_list == null)
                {
                    s_list = (ITaskbarList3)new TaskbarList();
                    s_list.HrInit();
                }

                return s_list;
            }
        }

        public static int SetState(IntPtr hwnd, int flags) { return List.SetProgressState(hwnd, flags); }

        public static int SetValue(IntPtr hwnd, ulong completed, ulong total) { return List.SetProgressValue(hwnd, completed, total); }

        public static int SetOverlay(IntPtr hwnd, IntPtr icon) { return List.SetOverlayIcon(hwnd, icon, "WacUI test"); }
    }
}
'@

# TBPFLAG
$none = 0; $indeterminate = 1; $normal = 2; $error_ = 4; $paused = 8

$form = New-Object System.Windows.Forms.Form
$form.Text = 'WacUI test progress'
$form.Size = New-Object System.Drawing.Size(360, 120)
$form.StartPosition = 'CenterScreen'
$label = New-Object System.Windows.Forms.Label
$label.Dock = 'Fill'
$label.TextAlign = 'MiddleCenter'
$label.Font = New-Object System.Drawing.Font('Segoe UI', 11)
$form.Controls.Add($label)

$steps = New-Object System.Collections.Generic.List[object]
$total = [Math]::Max(1, $Seconds * 10)
for ($i = 0; $i -le $total; $i++) { $steps.Add(@('value', $i)) }
$steps.Add(@('overlay', 'warning'))
foreach ($s in @(@('state', $paused, 'En pause'), @('state', $error_, 'Erreur'), @('state', $indeterminate, 'Indéterminée'))) {
    for ($i = 0; $i -lt 25; $i++) { $steps.Add($s) }
}
$steps.Add(@('overlay', $null))
$steps.Add(@('state', $none, 'Terminé'))
for ($i = 0; $i -lt 10; $i++) { $steps.Add(@('wait')) }
$index = 0

$timer = New-Object System.Windows.Forms.Timer
$timer.Interval = 100
$timer.Add_Tick({
    if ($index -ge $steps.Count) {
        $timer.Stop()
        $form.Close()
        return
    }

    $step = $steps[$index]
    $script:index++
    $hwnd = $form.Handle
    switch ($step[0]) {
        'value' {
            if ($step[1] -eq 0) { [void][WacUITest.Taskbar]::SetState($hwnd, $normal) }
            [void][WacUITest.Taskbar]::SetValue($hwnd, [uint64]$step[1], [uint64]$total)
            $label.Text = 'Progression : {0} %' -f [int](100 * $step[1] / $total)
        }
        'state' {
            [void][WacUITest.Taskbar]::SetState($hwnd, $step[1])
            $label.Text = $step[2]
        }
        'overlay' {
            $icon = if ($step[1]) { [System.Drawing.SystemIcons]::Warning.Handle } else { [IntPtr]::Zero }
            [void][WacUITest.Taskbar]::SetOverlay($hwnd, $icon)
        }
    }
})

# ITaskbarList3 works once the taskbar has created the window's button.
$form.Add_Shown({ $timer.Start() })

Write-Host 'Fenêtre « WacUI test progress » ouverte : regardez son icône dans le Dock.'
[void]$form.ShowDialog()
Write-Host 'Terminé.'
