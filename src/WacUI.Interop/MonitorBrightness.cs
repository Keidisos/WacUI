using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Devices.Display;
using Windows.Win32.Graphics.Gdi;

namespace WacUI.Interop;

/// <summary>
/// An external monitor whose brightness can be read and set over DDC/CI (documented Monitor
/// Configuration API). Each call talks to the monitor over the cable and may take tens of
/// milliseconds: call from a background thread.
/// </summary>
public sealed class DdcMonitor : IDisposable
{
    private PHYSICAL_MONITOR _monitor;

    private DdcMonitor(PHYSICAL_MONITOR monitor, uint minimum, uint maximum, string deviceName, int index, PixelRect bounds)
    {
        _monitor = monitor;
        Minimum = minimum;
        Maximum = maximum;
        DeviceName = deviceName;
        Index = index;
        Bounds = bounds;
        Description = monitor.szPhysicalMonitorDescription.ToString().Trim();
    }

    /// <summary>GDI name of the display it shows (\\.\DISPLAY1...).</summary>
    public string DeviceName { get; }

    /// <summary>Its rank among the physical monitors of that display (mirrored screens share one).</summary>
    public int Index { get; }

    /// <summary>Where that display is on the desktop, in physical pixels.</summary>
    public PixelRect Bounds { get; }

    /// <summary>The driver's description (often only "Generic PnP Monitor").</summary>
    public string Description { get; }

    public uint Minimum { get; }

    public uint Maximum { get; }

    /// <summary>The monitors of the desktop that answer a brightness request.</summary>
    public static unsafe IReadOnlyList<DdcMonitor> OpenAll()
    {
        var handles = new List<HMONITOR>();
        PInvoke.EnumDisplayMonitors(HDC.Null, (RECT?)null, (monitor, _, _, _) =>
        {
            handles.Add(monitor);
            return true;
        }, default);

        var result = new List<DdcMonitor>();
        foreach (var handle in handles)
        {
            var info = new MONITORINFOEXW();
            info.monitorInfo.cbSize = (uint)sizeof(MONITORINFOEXW);
            if (!PInvoke.GetMonitorInfo(handle, (MONITORINFO*)&info))
            {
                continue;
            }

            var r = info.monitorInfo.rcMonitor;
            var bounds = new PixelRect(r.left, r.top, r.right, r.bottom);
            var deviceName = info.szDevice.ToString();
            if (!PInvoke.GetNumberOfPhysicalMonitorsFromHMONITOR(handle, out var count) || count == 0)
            {
                continue;
            }

            var monitors = new PHYSICAL_MONITOR[count];
            fixed (PHYSICAL_MONITOR* first = monitors)
            {
                if (!PInvoke.GetPhysicalMonitorsFromHMONITOR(handle, count, first))
                {
                    continue;
                }
            }

            for (var index = 0; index < monitors.Length; index++)
            {
                var monitor = monitors[index];
                if (Read(monitor.hPhysicalMonitor) is { } range)
                {
                    result.Add(new DdcMonitor(monitor, range.Min, range.Max, deviceName, index, bounds));
                }
                else
                {
                    Close(monitor);
                }
            }
        }

        return result;
    }

    /// <summary>Current brightness from 0 to 1, or null when the monitor does not answer.</summary>
    public double? Get() =>
        Read(_monitor.hPhysicalMonitor) is { } range ? (double)(range.Current - range.Min) / (range.Max - range.Min) : null;

    /// <summary>Sets the brightness, from 0 to 1.</summary>
    public bool Set(double fraction)
    {
        var value = Minimum + (uint)Math.Round(Math.Clamp(fraction, 0, 1) * (Maximum - Minimum));
        return PInvoke.SetMonitorBrightness(_monitor.hPhysicalMonitor, value) != 0;
    }

    public void Dispose()
    {
        if (_monitor.hPhysicalMonitor != default)
        {
            Close(_monitor);
            _monitor = default;
        }
    }

    private static unsafe (uint Min, uint Current, uint Max)? Read(HANDLE monitor)
    {
        uint min, current, max;
        return PInvoke.GetMonitorBrightness(monitor, &min, &current, &max) != 0 && max > min ? (min, current, max) : null;
    }

    private static unsafe void Close(PHYSICAL_MONITOR monitor) => PInvoke.DestroyPhysicalMonitors(1, &monitor);
}
