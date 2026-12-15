using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using WacUI.Core.Settings;
using WacUI.Interop;
using WacUI.Themes;
using WacUI.Views;

namespace WacUI.Services;

/// <summary>Which monitor the bar of a DI scope belongs to (null: the primary monitor).</summary>
public sealed class BarTarget
{
    public string? MonitorDevice { get; set; }
}

/// <summary>A top bar or a Dock window, tied to one monitor.</summary>
public interface IShellBar
{
    /// <summary>GDI device name of the bar's monitor; null for the primary monitor.</summary>
    string? MonitorDevice { get; }

    /// <summary>
    /// The monitor's scale changed while the bar was on screen. WPF windows with transparency do
    /// not survive that reliably (lost hover effects), so the manager replaces the window.
    /// </summary>
    event EventHandler? RecreateRequested;
}

internal static class ShellBarDpi
{
    /// <summary>A new bar moves to its monitor (and may change DPI) during its first seconds.</summary>
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(2);

    /// <summary>True when a DPI change comes from the monitor's scale changing under a placed bar.</summary>
    public static bool IsLiveScaleChange(DateTime readyAtUtc) =>
        readyAtUtc != DateTime.MaxValue && DateTime.UtcNow - readyAtUtc > SettleTime;
}

/// <summary>
/// Owns the bars: a top bar and a Dock on the primary monitor, plus one of each on every other
/// monitor when <see cref="TopBarSettings.AllMonitors"/> / <see cref="DockSettings.AllMonitors"/>
/// are on. Each bar lives in its own DI scope (window and per-bar view models), so it can be
/// closed and disposed when its monitor goes away, or rebuilt after a scale change.
/// </summary>
public sealed class ShellBarsManager : IDisposable
{
    private enum Kind
    {
        TopBar,
        Dock,
    }

    private readonly IServiceScopeFactory _scopes;
    private readonly AppSettings _settings;
    private readonly ILogger<ShellBarsManager> _logger;
    private readonly Dictionary<(Kind Kind, string? Device), (IServiceScope Scope, Window Window)> _bars = [];
    private bool _syncPending;
    private bool _stopped;

    public ShellBarsManager(IServiceScopeFactory scopes, AppSettings settings, ILogger<ShellBarsManager> logger)
    {
        _scopes = scopes;
        _settings = settings;
        _logger = logger;
    }

    private bool AnyOnAllMonitors => _settings.TopBar.AllMonitors || _settings.Dock.AllMonitors;

    /// <summary>Shows the bars. Call once on the UI thread.</summary>
    public void Start()
    {
        Open(Kind.TopBar, null);
        Open(Kind.Dock, null);
        if (AnyOnAllMonitors)
        {
            Sync();
        }

        // Raised on the UI thread (SystemEvents posts to the subscriber's context).
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    /// <summary>
    /// Closes and reopens the top bars and/or the Docks, which then read the settings again
    /// (overlap mode, monitors, sizes). UI thread.
    /// </summary>
    public void Rebuild(bool topBars, bool docks)
    {
        if (_stopped || (!topBars && !docks))
        {
            return;
        }

        foreach (var key in _bars.Keys.Where(k => k.Kind == Kind.TopBar ? topBars : docks).ToList())
        {
            Close(key);
        }

        if (topBars)
        {
            Open(Kind.TopBar, null);
        }

        if (docks)
        {
            Open(Kind.Dock, null);
        }

        Sync();
        _logger.LogInformation("Bars rebuilt after a settings change (top bars: {TopBars}, Docks: {Docks})", topBars, docks);
#if DEBUG
        ReportLeaks();
#endif
    }

    private Window? Find(Kind kind, string? device) =>
        _bars.FirstOrDefault(b => b.Key.Kind == kind && string.Equals(b.Key.Device, device, StringComparison.OrdinalIgnoreCase)).Value.Window;

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (_syncPending || !AnyOnAllMonitors)
        {
            return;
        }

        _syncPending = true;
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            _syncPending = false;
            Sync();
        }, DispatcherPriority.Background);
    }

    /// <summary>One bar per secondary monitor: closes the bars of removed monitors, opens the new ones.</summary>
    private void Sync()
    {
        if (_stopped)
        {
            return;
        }

        var secondary = Monitors.GetAll()
            .Where(m => !m.IsPrimary)
            .Select(m => m.DeviceName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var key in _bars.Keys.Where(k => k.Device is not null && (!secondary.Contains(k.Device) || !Enabled(k.Kind))).ToList())
        {
            Close(key);
            _logger.LogInformation("{Kind} closed: monitor {Device} removed (or now primary)", key.Kind, key.Device);
        }

        foreach (var kind in new[] { Kind.TopBar, Kind.Dock }.Where(Enabled))
        {
            foreach (var device in secondary.Where(d => Find(kind, d) is null))
            {
                Open(kind, device);
                _logger.LogInformation("{Kind} opened on monitor {Device}", kind, device);
            }
        }
    }

    private bool Enabled(Kind kind) => kind == Kind.TopBar ? _settings.TopBar.AllMonitors : _settings.Dock.AllMonitors;

    private void Open(Kind kind, string? device)
    {
        var scope = _scopes.CreateScope();
        scope.ServiceProvider.GetRequiredService<BarTarget>().MonitorDevice = device;
        Window window = kind == Kind.TopBar
            ? scope.ServiceProvider.GetRequiredService<TopBarWindow>()
            : scope.ServiceProvider.GetRequiredService<DockWindow>();
        ((IShellBar)window).RecreateRequested += (_, _) => ScheduleRecreate(kind, device, window);
        _bars[(kind, device)] = (scope, window);
        Motion.FadeIn(window);
        window.Show();
    }

    private void Close((Kind Kind, string? Device) key)
    {
        if (!_bars.Remove(key, out var bar))
        {
            return;
        }

        bar.Window.Close();
        bar.Scope.Dispose();
#if DEBUG
        _closed.Add((key.Kind, new WeakReference(bar.Window), new WeakReference(bar.Scope)));
#endif
    }

#if DEBUG
    private readonly List<(Kind Kind, WeakReference Window, WeakReference Scope)> _closed = [];

    /// <summary>Debug: closed bars must be collectable; one still alive is held by a subscription.</summary>
    private void ReportLeaks()
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            var alive = _closed.Where(c => c.Window.IsAlive).ToList();
            _logger.LogDebug("Leak check: {Alive} of {Closed} closed bars still in memory ({Kinds}); managed heap {Heap:N0} KB",
                alive.Count, _closed.Count, string.Join(", ", alive.Select(a => a.Kind)), GC.GetTotalMemory(false) / 1024);
        }, DispatcherPriority.ApplicationIdle);
    }
#endif

    private void ScheduleRecreate(Kind kind, string? device, Window window)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            // Only the bar that asked, if it is still the live one.
            if (_stopped || !ReferenceEquals(Find(kind, device), window))
            {
                return;
            }

            _logger.LogInformation("{Kind} on {Monitor}: scale changed, window rebuilt", kind, device ?? "primary monitor");
            Close((kind, device));
            Open(kind, device);
        }, DispatcherPriority.Background);
    }

    public void Dispose()
    {
        _stopped = true;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        foreach (var (scope, _) in _bars.Values)
        {
            scope.Dispose();
        }

        _bars.Clear();
    }
}
