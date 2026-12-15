using System.Drawing;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.HiDpi;

namespace WacUI.Interop;

/// <summary>One display: GDI device name (stable while it stays connected), rectangles in physical pixels, DPI.</summary>
public sealed record MonitorDescription(string DeviceName, PixelRect Bounds, PixelRect WorkArea, uint Dpi, bool IsPrimary);

public static unsafe class Monitors
{
    private const uint MONITORINFOF_PRIMARY = 1;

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

    /// <summary>All the displays of the desktop, the primary one first.</summary>
    public static IReadOnlyList<MonitorDescription> GetAll()
    {
        var handles = new List<HMONITOR>();
        PInvoke.EnumDisplayMonitors(HDC.Null, (RECT?)null, (monitor, _, _, _) =>
        {
            handles.Add(monitor);
            return true;
        }, default);

        var result = new List<MonitorDescription>(handles.Count);
        foreach (var handle in handles)
        {
            var info = new MONITORINFOEXW();
            info.monitorInfo.cbSize = (uint)sizeof(MONITORINFOEXW);
            if (!PInvoke.GetMonitorInfo(handle, (MONITORINFO*)&info))
            {
                continue;
            }
            var r = info.monitorInfo.rcMonitor;
            var w = info.monitorInfo.rcWork;
            result.Add(new MonitorDescription(
                info.szDevice.ToString(),
                new PixelRect(r.left, r.top, r.right, r.bottom),
                new PixelRect(w.left, w.top, w.right, w.bottom),
                GetDpi(handle),
                (info.monitorInfo.dwFlags & MONITORINFOF_PRIMARY) != 0));
        }
        return result.OrderByDescending(m => m.IsPrimary).ToList();
    }

    /// <summary>DPI of the monitor the window is on (96 = 100 %).</summary>
    public static uint GetDpi(nint hwnd)
    {
        var dpi = PInvoke.GetDpiForWindow(new HWND(hwnd));
        return dpi == 0 ? 96u : dpi;
    }

    private static uint GetDpi(HMONITOR monitor) =>
        PInvoke.GetDpiForMonitor(monitor, MONITOR_DPI_TYPE.MDT_EFFECTIVE_DPI, out var dpiX, out _).Succeeded && dpiX != 0 ? dpiX : 96u;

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
