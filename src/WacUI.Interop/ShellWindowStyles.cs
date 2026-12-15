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

    /// <summary>Moves and sizes the window in physical pixels, topmost, without activating it.</summary>
    public static void PlaceTopmost(nint hwnd, PixelRect rect) =>
        PInvoke.SetWindowPos(new HWND(hwnd), new HWND(-1), rect.Left, rect.Top, rect.Width, rect.Height,
            SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);

    public const int WM_NCACTIVATE = 0x0086;

    /// <summary>
    /// Asks the window to draw itself (and its DWM backdrop) in the active state, even though
    /// a non-activating window is never really active. Pair it with <see cref="HandleNcActivate"/>.
    /// </summary>
    public static void DrawAsActive(nint hwnd) =>
        PInvoke.SendMessage(new HWND(hwnd), WM_NCACTIVATE, new WPARAM(1), new LPARAM(0));

    /// <summary>
    /// Window-procedure helper: turns every WM_NCACTIVATE into "active" so the backdrop
    /// never falls back to its inactive solid colour.
    /// </summary>
    public static nint HandleNcActivate(nint hwnd, nint lParam) =>
        PInvoke.DefWindowProc(new HWND(hwnd), WM_NCACTIVATE, new WPARAM(1), new LPARAM(lParam));
}
