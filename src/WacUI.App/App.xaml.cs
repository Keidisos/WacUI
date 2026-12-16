using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using WacUI.Core;
using WacUI.Core.Clock;
using WacUI.Core.Lifetime;
using WacUI.Hosting;
using WacUI.Services;
using WacUI.Themes;
using WacUI.ViewModels;
using WacUI.Views;

namespace WacUI;

public partial class App : Application
{
    private static readonly TimeSpan HostStopTimeout = TimeSpan.FromSeconds(5);

    private readonly IHost _host;
    private readonly ILogger<App> _logger;
    private ShutdownSignal? _shutdownSignal;
    private ClockService? _clock;

    public App(IHost host)
    {
        _host = host;
        _logger = host.Services.GetRequiredService<ILogger<App>>();
        InitializeComponent();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        _host.Start();

        _shutdownSignal = _host.Services.GetRequiredService<ShutdownSignal>();
        _shutdownSignal.Requested += OnShutdownRequested;
        _shutdownSignal.Start();

        if (_host.Services.GetRequiredService<DevOptions>().DryRunSession)
        {
            _logger.LogWarning("--dry-run-session: session actions will only be logged");
        }
        if (_host.Services.GetRequiredService<DevOptions>().FakeProviders)
        {
            _logger.LogWarning("--fake-providers: battery, Wi-Fi, Bluetooth, brightness and media are simulated");
        }

        _host.Services.GetRequiredService<ThemeManager>().Initialize();

        // Keep the clock right after a manual time change or a resume from sleep.
        _clock = _host.Services.GetRequiredService<ClockService>();
        SystemEvents.TimeChanged += OnSystemTimeChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        _host.Services.GetRequiredService<ShellBarsManager>().Start();
        _host.Services.GetRequiredService<TaskbarHider>().Start();
        _host.Services.GetRequiredService<NotificationAreaService>().Start();
        _ = PrepareLaunchpadAsync();

        _logger.LogInformation("WacUI started");

#if DEBUG
        DevDiagnostics.Apply(e.Args, Dispatcher);
        if (e.Args.FirstOrDefault(a => a.StartsWith("--open-settings", StringComparison.OrdinalIgnoreCase)) is { } openSettings)
        {
            // Debug: opens the settings window at start-up, on a page (--open-settings=dock).
            Dispatcher.BeginInvoke(() =>
            {
                _host.Services.GetRequiredService<DialogService>().ShowSettings(openSettings.Split('=', 2).ElementAtOrDefault(1));
            }, DispatcherPriority.ApplicationIdle);
        }
        if (e.Args.Contains("--open-confirm", StringComparer.OrdinalIgnoreCase))
        {
            // Debug: shows the confirmation asked before restarting; the answer is only logged.
            Dispatcher.BeginInvoke(() =>
            {
                var confirmed = _host.Services.GetRequiredService<DialogService>().ConfirmSessionAction(WacUI.Core.Session.SessionAction.Restart);
                _logger.LogInformation("Debug confirmation answered: {Confirmed}", confirmed);
            }, DispatcherPriority.ApplicationIdle);
        }
        var cycleLaunchpad = e.Args.Contains("--launchpad-cycle", StringComparer.OrdinalIgnoreCase);
        var launchpadMenu = e.Args.FirstOrDefault(a => a.StartsWith("--open-launchpad-menu=", StringComparison.OrdinalIgnoreCase))?.Split('=', 2)[1];
        if (launchpadMenu is not null)
        {
            // Debug: opens the Launchpad, then the context menu of an app (part of its name).
            Dispatcher.BeginInvoke(async () =>
            {
                var primary = WacUI.Interop.Monitors.GetAll()[0];
                var launchpad = _host.Services.GetRequiredService<LaunchpadWindow>();
                launchpad.Toggle(primary, primary.WorkArea.Bottom - (int)(70 * primary.Dpi / 96));
                await Task.Delay(TimeSpan.FromSeconds(2));
                launchpad.OpenMenuFor(launchpadMenu);
            }, DispatcherPriority.ApplicationIdle);
        }
        else if (cycleLaunchpad || e.Args.Contains("--open-launchpad", StringComparer.OrdinalIgnoreCase))
        {
            // Debug: opens the Launchpad at start-up, to check it without clicking the Dock;
            // --launchpad-cycle closes it 5 s later (memory measures after a use).
            Dispatcher.BeginInvoke(async () =>
            {
                var primary = WacUI.Interop.Monitors.GetAll()[0];
                var launchpad = _host.Services.GetRequiredService<LaunchpadWindow>();
                void Mark(string step) => _logger.LogInformation("Launchpad cycle: {Step}, private {Private} MB", step,
                    System.Diagnostics.Process.GetCurrentProcess().PrivateMemorySize64 / (1024 * 1024));
                Mark("before");
                launchpad.Toggle(primary, primary.WorkArea.Bottom - (int)(70 * primary.Dpi / 96));
                if (cycleLaunchpad)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(300));
                    Mark("shown");
                    await Task.Delay(TimeSpan.FromSeconds(5));
                    Mark("after the helper");
                    launchpad.CloseLaunchpad("debug cycle");
                    await Task.Delay(TimeSpan.FromSeconds(3));
                    Mark("closed");
                    var before = GC.GetGCMemoryInfo();
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();
                    var after = GC.GetGCMemoryInfo();
                    _logger.LogInformation("Launchpad cycle: managed heap {Before} KB, {After} KB after GC (committed {Committed} KB)",
                        before.HeapSizeBytes / 1024, after.HeapSizeBytes / 1024, after.TotalCommittedBytes / 1024);
                    Mark("after GC");
                }
            }, DispatcherPriority.ApplicationIdle);
        }
#endif
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _logger.LogInformation("Windows session ending ({Reason})", e.ReasonSessionEnding);
        CrashHandlers.RestoreShell("session ending");
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _logger.LogInformation("Exiting (code {ExitCode})", e.ApplicationExitCode);
        // First give the notification area back: the shell calls below then go straight to Explorer.
        _host.Services.GetRequiredService<NotificationAreaService>().Dispose();
        CrashHandlers.RestoreShell("exit");

        SystemEvents.TimeChanged -= OnSystemTimeChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        if (_shutdownSignal is not null)
        {
            _shutdownSignal.Requested -= OnShutdownRequested;
        }

        try
        {
            _host.StopAsync(HostStopTimeout).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Host did not stop cleanly");
        }

        base.OnExit(e);
    }

    /// <summary>
    /// Some time after start-up (not to slow it down), lets the helper process prepare the
    /// Launchpad catalog if needed, so the first opening shows every app and icon at once.
    /// </summary>
    private async Task PrepareLaunchpadAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15));
            await _host.Services.GetRequiredService<LaunchpadViewModel>().PrepareAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not prepare the Launchpad catalog");
        }
    }

    private void OnSystemTimeChanged(object? sender, EventArgs e)
    {
        _logger.LogInformation("System time changed");
        _clock?.Refresh();
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            _logger.LogInformation("Resumed from sleep");
            _clock?.Refresh();
        }
    }

    private void OnShutdownRequested(object? sender, EventArgs e)
    {
        _logger.LogInformation("Shutdown requested through {EventName}", AppIdentity.ShutdownEventName);
        Dispatcher.BeginInvoke(new Action(() => Shutdown()));
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _logger.LogCritical(e.Exception, "Unhandled UI exception; shutting down");
        CrashHandlers.RestoreShell("Dispatcher.UnhandledException");
        e.Handled = true;
        Shutdown(1);
    }
}
