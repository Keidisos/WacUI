using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using WacUI.Core.Settings;
using WacUI.Interop;
using WacUI.Views;

namespace WacUI.Services;

/// <summary>Which monitor the top bar of a DI scope belongs to (null: the primary monitor).</summary>
public sealed class TopBarTarget
{
    public string? MonitorDevice { get; set; }
}

/// <summary>
/// Owns the top bars: the one on the primary monitor, plus one on every other monitor when
/// <see cref="TopBarSettings.AllMonitors"/> is on. Each bar lives in its own DI scope (window
/// and view models), so a bar can be closed and disposed when its monitor is unplugged.
/// </summary>
public sealed class TopBarManager : IDisposable
{
    private readonly IServiceScopeFactory _scopes;
    private readonly TopBarSettings _settings;
    private readonly ILogger<TopBarManager> _logger;
    private readonly Dictionary<string, (IServiceScope Scope, TopBarWindow Window)> _secondary = new(StringComparer.OrdinalIgnoreCase);
    private IServiceScope? _primaryScope;
    private bool _syncPending;

    public TopBarManager(IServiceScopeFactory scopes, AppSettings settings, ILogger<TopBarManager> logger)
    {
        _scopes = scopes;
        _settings = settings.TopBar;
        _logger = logger;
    }

    /// <summary>Shows the bars. Call once on the UI thread.</summary>
    public void Start()
    {
        _primaryScope = _scopes.CreateScope();
        _primaryScope.ServiceProvider.GetRequiredService<TopBarWindow>().Show();

        if (_settings.AllMonitors)
        {
            Sync();
            // Raised on the UI thread (SystemEvents posts to the subscriber's context).
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (_syncPending)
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
        var wanted = Monitors.GetAll()
            .Where(m => !m.IsPrimary)
            .Select(m => m.DeviceName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var device in _secondary.Keys.Where(d => !wanted.Contains(d)).ToList())
        {
            var (scope, window) = _secondary[device];
            _secondary.Remove(device);
            window.Close();
            scope.Dispose();
            _logger.LogInformation("Monitor {Device} removed (or now primary): its top bar is closed", device);
        }

        foreach (var device in wanted.Where(d => !_secondary.ContainsKey(d)))
        {
            var scope = _scopes.CreateScope();
            scope.ServiceProvider.GetRequiredService<TopBarTarget>().MonitorDevice = device;
            var window = scope.ServiceProvider.GetRequiredService<TopBarWindow>();
            _secondary[device] = (scope, window);
            window.Show();
            _logger.LogInformation("Top bar opened on monitor {Device}", device);
        }
    }

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        foreach (var (scope, _) in _secondary.Values)
        {
            scope.Dispose();
        }
        _secondary.Clear();
        _primaryScope?.Dispose();
    }
}
