using System.Management;
using Microsoft.Extensions.Logging;
using WacUI.Interop;

namespace WacUI.Core.Display;

/// <summary>One display whose brightness can be set.</summary>
/// <param name="Id">Stable while the display stays connected.</param>
/// <param name="Name">What the user calls it: the monitor's name, or "Écran intégré".</param>
/// <param name="Percent">0 to 100.</param>
public sealed record DisplayBrightness(string Id, string Name, double Percent);

public interface IBrightnessService
{
    /// <summary>At least one display whose brightness Windows lets us set.</summary>
    bool IsSupported { get; }

    /// <summary>Those displays: the built-in panel first, then the monitors from left to right.</summary>
    IReadOnlyList<DisplayBrightness> Displays { get; }

    /// <summary>Displays or brightness changed (any thread).</summary>
    event EventHandler? Changed;

    /// <summary>Looks for the displays again and reads their brightness (in the background).</summary>
    void Refresh();

    /// <summary>Sets one display, 0 to 100 (in the background, the latest value wins).</summary>
    void Set(string id, double percent);
}

/// <summary>
/// Display brightness with documented APIs: WMI (WmiMonitorBrightness) for built-in laptop
/// panels, DDC/CI (Monitor Configuration API) for external monitors that support it, each
/// display on its own. Both are slow, so every call runs on one background worker. Neither
/// exists in a VM: the sliders are then hidden.
/// </summary>
public sealed class BrightnessService : IBrightnessService, IDisposable
{
    public const string BuiltInId = "builtin";
    private const string WmiScope = @"root\WMI";

    private readonly ILogger<BrightnessService> _logger;
    private readonly SemaphoreSlim _wake = new(0);
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private readonly Dictionary<string, double> _pending = new(StringComparer.Ordinal);
    private List<DdcMonitor> _ddc = [];
    private Dictionary<string, DdcMonitor> _ddcById = new(StringComparer.Ordinal);
    private ManagementEventWatcher? _watcher;
    private bool _hasWmi;
    private bool _refreshRequested;
    private IReadOnlyList<DisplayBrightness> _displays = [];
    private string? _logged;

    public BrightnessService(ILogger<BrightnessService> logger)
    {
        _logger = logger;
        _ = Task.Run(WorkAsync);
        Refresh();
    }

    public bool IsSupported => Displays.Count > 0;

    public IReadOnlyList<DisplayBrightness> Displays
    {
        get { lock (_gate) { return _displays; } }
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

    public void Set(string id, double percent)
    {
        lock (_gate)
        {
            var value = Math.Clamp(percent, 0, 100);
            _pending[id] = value;
            _displays = [.. _displays.Select(d => d.Id == id ? d with { Percent = value } : d)];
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
            KeyValuePair<string, double>[] pending;
            lock (_gate)
            {
                refresh = _refreshRequested;
                pending = [.. _pending];
                _refreshRequested = false;
                _pending.Clear();
            }

            foreach (var (id, value) in pending)
            {
                try
                {
                    Apply(id, value);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Brightness: could not set {Display}", id);
                }
            }

            if (refresh)
            {
                try
                {
                    Probe();
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Brightness: could not read the displays");
                }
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

        _ddc = [.. SafeOpenDdc().OrderBy(m => m.Bounds.Left).ThenBy(m => m.Bounds.Top).ThenBy(m => m.Index)];
        _ddcById = _ddc.ToDictionary(IdOf, StringComparer.Ordinal);

        _hasWmi = wmi is not null;
        if (_hasWmi)
        {
            StartWatcher();
        }
        else
        {
            StopWatcher();
        }

        var names = SafeMonitorNames();
        var found = new List<DisplayBrightness>();
        if (wmi is { } builtIn)
        {
            found.Add(new DisplayBrightness(BuiltInId, "Écran intégré", builtIn));
        }

        var labels = DisplayLabels.Make(_ddc.Select(m => names.GetValueOrDefault(m.DeviceName) ?? m.Description).ToList());
        for (var i = 0; i < _ddc.Count; i++)
        {
            var value = _ddc[i].Get();
            found.Add(new DisplayBrightness(IdOf(_ddc[i]), labels[i], value is { } v ? Math.Round(v * 100) : 0));
        }

        bool changed;
        lock (_gate)
        {
            // A value being set wins over the one just read.
            found = [.. found.Select(d => _pending.TryGetValue(d.Id, out var p) ? d with { Percent = p } : d)];
            changed = !found.SequenceEqual(_displays, DisplayComparer.Instance);
            _displays = found;
        }

        var summary = string.Join(", ", found.Select(d => $"{d.Name} {d.Percent} %"));
        if (summary != _logged)
        {
            _logged = summary;
            _logger.LogInformation("Brightness: {Count} display(s) ({Displays}); built-in panel {Wmi}, {Ddc} over DDC/CI",
                found.Count, found.Count == 0 ? "none" : summary, _hasWmi ? "yes" : "no", _ddc.Count);
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Apply(string id, double percent)
    {
        if (id == BuiltInId)
        {
            if (!_hasWmi)
            {
                return;
            }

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
        else if (_ddcById.TryGetValue(id, out var monitor) && !monitor.Set(percent / 100))
        {
            _logger.LogDebug("Brightness: {Display} did not take the new value", id);
        }
    }

    private static string IdOf(DdcMonitor monitor) => $"{monitor.DeviceName}#{monitor.Index}";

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

    private IReadOnlyDictionary<string, string> SafeMonitorNames()
    {
        try
        {
            return MonitorNames.Get();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Brightness: monitor names unavailable");
            return new Dictionary<string, string>();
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
            var current = _displays.FirstOrDefault(d => d.Id == BuiltInId);
            if (current is null || _pending.ContainsKey(BuiltInId) || Math.Abs(value - current.Percent) < 0.5)
            {
                return;
            }

            _displays = [.. _displays.Select(d => d.Id == BuiltInId ? d with { Percent = value } : d)];
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Same displays, and no brightness that moved by half a percent or more.</summary>
    private sealed class DisplayComparer : IEqualityComparer<DisplayBrightness>
    {
        public static DisplayComparer Instance { get; } = new();

        public bool Equals(DisplayBrightness? x, DisplayBrightness? y) =>
            x is not null && y is not null && x.Id == y.Id && x.Name == y.Name && Math.Abs(x.Percent - y.Percent) < 0.5;

        public int GetHashCode(DisplayBrightness obj) => obj.Id.GetHashCode(StringComparison.Ordinal);
    }
}

/// <summary>Names shown for the monitors: their own, numbered when two are the same model.</summary>
public static class DisplayLabels
{
    public static IReadOnlyList<string> Make(IReadOnlyList<string?> names)
    {
        var cleaned = names.Select((n, i) => string.IsNullOrWhiteSpace(n) || IsGeneric(n) ? $"Écran {i + 1}" : n.Trim()).ToList();
        var duplicates = cleaned.GroupBy(n => n, StringComparer.CurrentCultureIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key)
            .ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        var seen = new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);
        return cleaned.Select(n =>
        {
            if (!duplicates.Contains(n))
            {
                return n;
            }

            seen[n] = seen.GetValueOrDefault(n) + 1;
            return $"{n} ({seen[n]})";
        }).ToList();
    }

    /// <summary>The descriptions a driver gives when it knows nothing better.</summary>
    private static bool IsGeneric(string name) =>
        name.Contains("Generic PnP", StringComparison.OrdinalIgnoreCase)
        || name.Contains("PnP générique", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Moniteur PnP", StringComparison.OrdinalIgnoreCase);
}
