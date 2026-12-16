using System.Management;
using Microsoft.Extensions.Logging;
using WacUI.Interop;

namespace WacUI.Core.Display;

public interface IBrightnessService
{
    /// <summary>At least one display whose brightness Windows lets us set.</summary>
    bool IsSupported { get; }

    /// <summary>Brightness of the first such display, 0 to 100.</summary>
    double Percent { get; }

    /// <summary>Support or brightness changed (any thread).</summary>
    event EventHandler? Changed;

    /// <summary>Looks for the displays again and reads their brightness (in the background).</summary>
    void Refresh();

    /// <summary>Sets every supported display, 0 to 100 (in the background, the latest value wins).</summary>
    void Set(double percent);
}

/// <summary>
/// Display brightness with documented APIs: WMI (WmiMonitorBrightness) for built-in laptop
/// panels, DDC/CI (Monitor Configuration API) for external monitors that support it. Both are
/// slow, so every call runs on one background worker. Neither exists in a VM: the slider is
/// then hidden.
/// </summary>
public sealed class BrightnessService : IBrightnessService, IDisposable
{
    private const string WmiScope = @"root\WMI";

    private readonly ILogger<BrightnessService> _logger;
    private readonly SemaphoreSlim _wake = new(0);
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private List<DdcMonitor> _ddc = [];
    private ManagementEventWatcher? _watcher;
    private bool _hasWmi;
    private bool _refreshRequested;
    private double? _pending;
    private double _percent;
    private bool _isSupported;
    private bool _loggedOnce;

    public BrightnessService(ILogger<BrightnessService> logger)
    {
        _logger = logger;
        _ = Task.Run(WorkAsync);
        Refresh();
    }

    public bool IsSupported
    {
        get { lock (_gate) { return _isSupported; } }
    }

    public double Percent
    {
        get { lock (_gate) { return _percent; } }
    }

    public event EventHandler? Changed;

    public void Refresh()
    {
        lock (_gate)
        {
            _refreshRequested = true;
        }

        _wake.Release();
    }

    public void Set(double percent)
    {
        lock (_gate)
        {
            _pending = Math.Clamp(percent, 0, 100);
            _percent = _pending.Value;
        }

        _wake.Release();
    }

    public void Dispose()
    {
        _stop.Cancel();
        _wake.Release();
        StopWatcher();
    }

    private async Task WorkAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await _wake.WaitAsync(_stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            bool refresh;
            double? pending;
            lock (_gate)
            {
                refresh = _refreshRequested;
                pending = _pending;
                _refreshRequested = false;
                _pending = null;
            }

            try
            {
                if (pending is { } value)
                {
                    Apply(value);
                }

                if (refresh)
                {
                    Probe();
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Brightness: request failed");
            }
        }

        foreach (var monitor in _ddc)
        {
            monitor.Dispose();
        }
    }

    private void Probe()
    {
        var wmi = ReadWmi();
        foreach (var monitor in _ddc)
        {
            monitor.Dispose();
        }

        _ddc = [.. SafeOpenDdc()];
        var ddc = _ddc.Select(m => m.Get()).FirstOrDefault(v => v is not null);

        _hasWmi = wmi is not null;
        if (_hasWmi)
        {
            StartWatcher();
        }
        else
        {
            StopWatcher();
        }

        var supported = _hasWmi || _ddc.Count > 0;
        var percent = wmi ?? (ddc is { } d ? Math.Round(d * 100) : 0);
        bool changed;
        lock (_gate)
        {
            changed = supported != _isSupported || (_pending is null && Math.Abs(percent - _percent) >= 0.5);
            _isSupported = supported;
            if (_pending is null)
            {
                _percent = percent;
            }
        }

        if (!_loggedOnce || changed)
        {
            _loggedOnce = true;
            _logger.LogInformation("Brightness: built-in display {Wmi}, {Count} external monitor(s) over DDC/CI, {Percent} %",
                _hasWmi ? "yes" : "no", _ddc.Count, percent);
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Apply(double percent)
    {
        if (_hasWmi)
        {
            using var methods = new ManagementClass(WmiScope, "WmiMonitorBrightnessMethods", null);
            foreach (ManagementObject instance in methods.GetInstances())
            {
                using (instance)
                {
                    // Timeout (s), brightness (%).
                    instance.InvokeMethod("WmiSetBrightness", [1u, (byte)Math.Round(percent)]);
                }
            }
        }

        foreach (var monitor in _ddc)
        {
            monitor.Set(percent / 100);
        }
    }

    private double? ReadWmi()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(WmiScope, "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active = TRUE");
            using var results = searcher.Get();
            foreach (ManagementObject item in results)
            {
                using (item)
                {
                    return Convert.ToDouble(item["CurrentBrightness"]);
                }
            }
        }
        catch (ManagementException)
        {
            // No WMI brightness provider: not a laptop panel (WBEM_E_NOT_SUPPORTED).
        }
        catch (System.Runtime.InteropServices.COMException)
        {
        }

        return null;
    }

    private IEnumerable<DdcMonitor> SafeOpenDdc()
    {
        try
        {
            return DdcMonitor.OpenAll();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Brightness: DDC/CI unavailable");
            return [];
        }
    }

    // Brightness keys of a laptop change the panel behind our back: follow them.
    private void StartWatcher()
    {
        if (_watcher is not null)
        {
            return;
        }

        try
        {
            _watcher = new ManagementEventWatcher(WmiScope, "SELECT * FROM WmiMonitorBrightnessEvent");
            _watcher.EventArrived += OnWmiEvent;
            _watcher.Start();
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException)
        {
            _logger.LogDebug(ex, "Brightness: no change notifications");
            _watcher?.Dispose();
            _watcher = null;
        }
    }

    private void StopWatcher()
    {
        if (_watcher is null)
        {
            return;
        }

        try
        {
            _watcher.EventArrived -= OnWmiEvent;
            _watcher.Stop();
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException)
        {
        }

        _watcher.Dispose();
        _watcher = null;
    }

    private void OnWmiEvent(object sender, EventArrivedEventArgs e)
    {
        double value;
        try
        {
            value = Convert.ToDouble(e.NewEvent["Brightness"]);
        }
        catch (ManagementException)
        {
            return;
        }

        lock (_gate)
        {
            if (_pending is not null || Math.Abs(value - _percent) < 0.5)
            {
                return;
            }

            _percent = value;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}
