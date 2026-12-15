using Microsoft.Extensions.DependencyInjection;
using Serilog;
using WacUI.Core;
using WacUI.Core.Lifetime;
using WacUI.Core.Taskbar;
using WacUI.Hosting;

namespace WacUI;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var paths = AppPaths.ForCurrentUser();
        paths.EnsureCreated();
        Log.Logger = LoggingSetup.CreateLogger(paths);
        var log = Log.ForContext(typeof(Program));

        try
        {
            log.Information("WacUI {Version} starting (PID {Pid}, args: {Args})",
                AppInfo.Version, Environment.ProcessId, args);

            if (RestoreTaskbarCommand.IsRequested(args))
            {
                return RestoreTaskbarCommand.Run(log);
            }

            if (CatalogCommand.IsRequested(args))
            {
                // Launchpad helper process: no single instance, no shell crash handlers.
                return CatalogCommand.Run(args, paths, log);
            }

            // After "Restart WacUI", the previous instance may still be closing: wait for it.
            var restarted = args.Contains(Services.AppLifetime.RestartedArgument, StringComparer.OrdinalIgnoreCase);
            using var instance = new SingleInstance(AppIdentity.SingleInstanceMutexName,
                restarted ? TimeSpan.FromSeconds(20) : TimeSpan.Zero);
            if (!instance.IsFirstInstance)
            {
                log.Warning("Another WacUI instance is already running; exiting");
                return 2;
            }

            using var host = AppHost.Build(args, paths);
            CrashHandlers.Install(host.Services.GetRequiredService<ITaskbarGuard>());

            var app = new App(host);
            var exitCode = app.Run();

            log.Information("WacUI exited with code {ExitCode}", exitCode);
            return exitCode;
        }
        catch (Exception ex)
        {
            log.Fatal(ex, "WacUI terminated unexpectedly");
            CrashHandlers.RestoreShell("fatal startup/run error");
            return 1;
        }
        finally
        {
            Log.CloseAndFlush();
        }
    }
}
