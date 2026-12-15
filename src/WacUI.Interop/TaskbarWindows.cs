using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

namespace WacUI.Interop;

/// <summary>
/// The Windows taskbar windows (Shell_TrayWnd on the primary monitor, Shell_SecondaryTrayWnd
/// on the others) and their auto-hide state. WacUI's own Shell_TrayWnd
/// (<see cref="NotifyAreaHost"/>) is never taken for Explorer's. Every method is safe to call from any thread.
/// </summary>
public static class TaskbarWindows
{
    public const string PrimaryClass = "Shell_TrayWnd";
    public const string SecondaryClass = "Shell_SecondaryTrayWnd";

    private const int ABS_AUTOHIDE = 0x1;
    private const int ABS_ALWAYSONTOP = 0x2;

    /// <summary>Message Explorer broadcasts when its taskbar is (re)created, e.g. after a restart.</summary>
    public static uint TaskbarCreatedMessage { get; } = PInvoke.RegisterWindowMessage("TaskbarCreated");

    public static bool IsTaskbarClass(string className) => className is PrimaryClass or SecondaryClass;

    /// <summary>Every taskbar window, primary first. Empty when Explorer is not running.</summary>
    public static IReadOnlyList<nint> FindAll()
    {
        var result = new List<nint>();
        var primary = new HWND(NotifyAreaHost.FindExplorerTray());
        if (!primary.IsNull)
        {
            result.Add(primary);
        }

        HWND after = HWND.Null;
        while (true)
        {
            after = PInvoke.FindWindowEx(HWND.Null, after, SecondaryClass, null);
            if (after.IsNull)
            {
                break;
            }

            result.Add(after);
        }

        return result;
    }

    /// <summary>Auto-hide setting of the taskbar, or null if Explorer's taskbar is not there.</summary>
    public static bool? GetAutoHide()
    {
        var primary = new HWND(NotifyAreaHost.FindExplorerTray());
        if (primary.IsNull)
        {
            return null;
        }

        var data = new APPBARDATA { cbSize = (uint)Marshal.SizeOf<APPBARDATA>(), hWnd = primary };
        return (PInvoke.SHAppBarMessage(PInvoke.ABM_GETSTATE, ref data) & ABS_AUTOHIDE) != 0;
    }

    /// <summary>Sets the taskbar auto-hide setting (the same one as in the taskbar settings). Returns false without a taskbar.</summary>
    public static bool SetAutoHide(bool autoHide)
    {
        var primary = new HWND(NotifyAreaHost.FindExplorerTray());
        if (primary.IsNull)
        {
            return false;
        }

        var data = new APPBARDATA
        {
            cbSize = (uint)Marshal.SizeOf<APPBARDATA>(),
            hWnd = primary,
            lParam = autoHide ? ABS_AUTOHIDE : ABS_ALWAYSONTOP,
        };
        PInvoke.SHAppBarMessage(PInvoke.ABM_SETSTATE, ref data);
        return true;
    }

    /// <summary>Shows or hides every taskbar window. Returns how many there were.</summary>
    public static int SetVisible(bool visible)
    {
        var bars = FindAll();
        foreach (var bar in bars)
        {
            PInvoke.ShowWindow(new HWND(bar), visible ? SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE : SHOW_WINDOW_CMD.SW_HIDE);
        }

        return bars.Count;
    }

    /// <summary>True if at least one taskbar window is visible.</summary>
    public static bool AnyVisible() => FindAll().Any(h => PInvoke.IsWindowVisible(new HWND(h)));
}
