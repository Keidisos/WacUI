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

    /// <summary>
    /// Work area of the primary monitor (bounds minus the taskbar and reserved AppBars), in
    /// physical pixels.
    /// </summary>
    public static PixelRect GetPrimaryWorkArea()
    {
        var monitor = PInvoke.MonitorFromPoint(new Point(0, 0), MONITOR_FROM_FLAGS.MONITOR_DEFAULTTOPRIMARY);
        return GetInfo(monitor).Work;
    }

    /// <summary>DPI of the monitor the window is on (96 = 100 %).</summary>
    public static uint GetDpi(nint hwnd)
    {
        var dpi = PInvoke.GetDpiForWindow(new HWND(hwnd));
        return dpi == 0 ? 96u : dpi;
    }

    private static PixelRect GetBounds(HMONITOR monitor) => GetInfo(monitor).Bounds;

    private static (PixelRect Bounds, PixelRect Work) GetInfo(HMONITOR monitor)
    {
        var info = new MONITORINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        if (!PInvoke.GetMonitorInfo(monitor, ref info))
        {
            throw new System.ComponentModel.Win32Exception();
        }
        var r = info.rcMonitor;
        var w = info.rcWork;
        return (new PixelRect(r.left, r.top, r.right, r.bottom), new PixelRect(w.left, w.top, w.right, w.bottom));
    }
}
