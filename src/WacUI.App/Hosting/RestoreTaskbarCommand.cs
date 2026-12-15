using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Serilog.Extensions.Logging;
using WacUI.Core;
using WacUI.Core.Taskbar;

namespace WacUI.Hosting;

/// <summary>
/// <c>WacUI.exe --restore-taskbar</c>: asks a running WacUI to exit (it restores the taskbar
/// itself), stops it if it does not, then restores the taskbar and the user's auto-hide
/// setting. Used by the uninstaller; also a rescue command like tools/restore-taskbar.ps1.
/// </summary>
internal static class RestoreTaskbarCommand
{
    public const string Argument = "--restore-taskbar";

    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(8);

    public static bool IsRequested(string[] args) =>
        args.Any(a => string.Equals(a, Argument, StringComparison.OrdinalIgnoreCase));

    public static int Run(Serilog.ILogger log)
    {
        StopRunningInstance(log);

        using ILoggerFactory factory = new SerilogLoggerFactory(Serilog.Log.Logger);
        var guard = new TaskbarGuard(new TaskbarControl(), new RegistryTaskbarStateStore(), factory.CreateLogger<TaskbarGuard>());
        guard.Restore();
        log.Information("--restore-taskbar done");
        return 0;
    }

    private static void StopRunningInstance(Serilog.ILogger log)
    {
        var others = Process.GetProcessesByName(AppIdentity.AppName).Where(p => p.Id != Environment.ProcessId).ToList();
        if (others.Count == 0)
        {
            return;
        }

        if (EventWaitHandle.TryOpenExisting(AppIdentity.ShutdownEventName, out var shutdown))
        {
            using (shutdown)
            {
                shutdown.Set();
                log.Information("Asked the running WacUI to exit");
            }
        }

        foreach (var process in others)
        {
            using (process)
            {
                if (!process.WaitForExit(ExitTimeout))
                {
                    log.Warning("WacUI (PID {Pid}) did not exit: stopping it", process.Id);
                    try
                    {
                        process.Kill();
                        process.WaitForExit(ExitTimeout);
                    }
                    catch (Exception ex)
                    {
                        log.Warning(ex, "Could not stop WacUI (PID {Pid})", process.Id);
                    }
                }
            }
        }
    }
}
