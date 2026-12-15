using System.Drawing;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;

namespace WacUI.Interop;

public static class Monitors
{
    /// <summary>Bounds of the primary monitor, in physical pixels.</summary>
    public static PixelRect GetPrimaryBounds()
    {
        var monitor = PInvoke.MonitorFromPoint(new Point(0, 0), MONITOR_FROM_FLAGS.MONITOR_DEFAULTTOPRIMARY);
        return GetBounds(monitor);
    }

    /// <summary>DPI of the monitor the window is on (96 = 100 %).</summary>
    public static uint GetDpi(nint hwnd)
    {
        var dpi = PInvoke.GetDpiForWindow(new HWND(hwnd));
        return dpi == 0 ? 96u : dpi;
    }

    private static PixelRect GetBounds(HMONITOR monitor)
    {
        var info = new MONITORINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        if (!PInvoke.GetMonitorInfo(monitor, ref info))
        {
            throw new System.ComponentModel.Win32Exception();
        }
        var r = info.rcMonitor;
        return new PixelRect(r.left, r.top, r.right, r.bottom);
    }
}
