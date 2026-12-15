using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace WacUI.Interop;

/// <summary>Extended window styles shared by every WacUI shell surface.</summary>
public static class ShellWindowStyles
{
    /// <summary>
    /// Hides the window from Alt+Tab and the taskbar (WS_EX_TOOLWINDOW, no WS_EX_APPWINDOW).
    /// With <paramref name="noActivate"/>, clicking it does not steal focus from the active app.
    /// Call from Window.SourceInitialized, before the window is shown.
    /// </summary>
    public static void Apply(nint hwnd, bool noActivate)
    {
        var handle = new HWND(hwnd);
        var style = (WINDOW_EX_STYLE)PInvoke.GetWindowLong(handle, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);

        style |= WINDOW_EX_STYLE.WS_EX_TOOLWINDOW;
        style &= ~WINDOW_EX_STYLE.WS_EX_APPWINDOW;
        if (noActivate)
        {
            style |= WINDOW_EX_STYLE.WS_EX_NOACTIVATE;
        }

        _ = PInvoke.SetWindowLong(handle, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, (int)style);
    }
}
