using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.UI.Controls;

namespace WacUI.Interop;

public enum WindowCorners
{
    Default = 0,
    Square = 1,
    Round = 2,
    RoundSmall = 3,
}

/// <summary>DWM effects for WacUI surfaces (Windows 11 22H2+).</summary>
public static unsafe class Dwm
{
    // Not in older SDK metadata.
    private const DWMWINDOWATTRIBUTE DWMWA_USE_IMMERSIVE_DARK_MODE = (DWMWINDOWATTRIBUTE)20;
    private const DWMWINDOWATTRIBUTE DWMWA_BORDER_COLOR = (DWMWINDOWATTRIBUTE)34;
    private const uint DWMWA_COLOR_NONE = 0xFFFFFFFE;

    /// <summary>
    /// Enables the system Acrylic backdrop (DWMSBT_TRANSIENTWINDOW). The WPF background
    /// must be transparent and the frame extended into the client area.
    /// Returns false if Windows refused it (older build, effects disabled...).
    /// </summary>
    public static bool TryEnableAcrylic(nint hwnd)
    {
        var handle = new HWND(hwnd);
        var margins = new MARGINS { cxLeftWidth = -1, cxRightWidth = -1, cyTopHeight = -1, cyBottomHeight = -1 };
        if (PInvoke.DwmExtendFrameIntoClientArea(handle, &margins).Failed)
        {
            return false;
        }
        var backdrop = DWM_SYSTEMBACKDROP_TYPE.DWMSBT_TRANSIENTWINDOW;
        return Set(handle, DWMWINDOWATTRIBUTE.DWMWA_SYSTEMBACKDROP_TYPE, &backdrop, sizeof(DWM_SYSTEMBACKDROP_TYPE));
    }

    public static void DisableBackdrop(nint hwnd)
    {
        var backdrop = DWM_SYSTEMBACKDROP_TYPE.DWMSBT_NONE;
        Set(new HWND(hwnd), DWMWINDOWATTRIBUTE.DWMWA_SYSTEMBACKDROP_TYPE, &backdrop, sizeof(DWM_SYSTEMBACKDROP_TYPE));
    }

    /// <summary>Dark backdrop/frame colours when <paramref name="dark"/> is true.</summary>
    public static void SetDarkMode(nint hwnd, bool dark)
    {
        BOOL value = dark;
        Set(new HWND(hwnd), DWMWA_USE_IMMERSIVE_DARK_MODE, &value, (uint)sizeof(BOOL));
    }

    public static void SetCorners(nint hwnd, WindowCorners corners)
    {
        var value = (DWM_WINDOW_CORNER_PREFERENCE)(int)corners;
        Set(new HWND(hwnd), DWMWINDOWATTRIBUTE.DWMWA_WINDOW_CORNER_PREFERENCE, &value, sizeof(DWM_WINDOW_CORNER_PREFERENCE));
    }

    /// <summary>Removes the 1-pixel Windows 11 window border.</summary>
    public static void HideBorder(nint hwnd)
    {
        var value = DWMWA_COLOR_NONE;
        Set(new HWND(hwnd), DWMWA_BORDER_COLOR, &value, sizeof(uint));
    }

    private static bool Set(HWND hwnd, DWMWINDOWATTRIBUTE attribute, void* value, uint size) =>
        PInvoke.DwmSetWindowAttribute(hwnd, attribute, value, size).Succeeded;
}
