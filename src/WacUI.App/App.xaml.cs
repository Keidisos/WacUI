using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WacUI.Core;
using WacUI.Core.Lifetime;
using WacUI.Hosting;
using WacUI.Views;

namespace WacUI;

public partial class App : Application
{
    private static readonly TimeSpan HostStopTimeout = TimeSpan.FromSeconds(5);

    private readonly IHost _host;
    private readonly ILogger<App> _logger;
    private ShutdownSignal? _shutdownSignal;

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

        _host.Services.GetRequiredService<DevBadgeWindow>().Show();

        _logger.LogInformation("WacUI started");

#if DEBUG
        DevDiagnostics.Apply(e.Args, Dispatcher);
#endif
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _logger.LogInformation("Windows session ending ({Reason})", e.ReasonSessionEnding);
        CrashHandlers.RestoreTaskbar("session ending");
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _logger.LogInformation("Exiting (code {ExitCode})", e.ApplicationExitCode);
        CrashHandlers.RestoreTaskbar("exit");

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

    private void OnShutdownRequested(object? sender, EventArgs e)
    {
        _logger.LogInformation("Shutdown requested through {EventName}", AppIdentity.ShutdownEventName);
        Dispatcher.BeginInvoke(new Action(() => Shutdown()));
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _logger.LogCritical(e.Exception, "Unhandled UI exception; shutting down");
        CrashHandlers.RestoreTaskbar("Dispatcher.UnhandledException");
        e.Handled = true;
        Shutdown(1);
    }
}
