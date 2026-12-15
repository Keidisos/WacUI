using Serilog;
using WacUI.Core.Taskbar;
using WacUI.Interop;

namespace WacUI.Hosting;

/// <summary>
/// Process-wide safety net: whatever happens, the Windows taskbar is restored and the
/// screen space reserved by WacUI's AppBars is released.
/// The UI-thread handler (Dispatcher) and SessionEnding live in <see cref="App"/>.
/// </summary>
internal static class CrashHandlers
{
    private static ITaskbarGuard? s_guard;

    // Resolved on each use: binds to Log.Logger as configured at that moment.
    private static ILogger Logger => Log.ForContext(typeof(CrashHandlers));

    public static void Install(ITaskbarGuard guard)
    {
        s_guard = guard;

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Logger.Fatal(e.ExceptionObject as Exception,
                "Unhandled exception (terminating: {IsTerminating})", e.IsTerminating);
            RestoreShell("AppDomain.UnhandledException");
            Log.CloseAndFlush();
        };

        // Not fatal in .NET: log it so background failures are visible, keep running.
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Logger.Error(e.Exception, "Unobserved task exception");
            e.SetObserved();
        };
    }

    /// <summary>Restores the taskbar and releases AppBar space. Idempotent, never throws.</summary>
    public static void RestoreShell(string reason)
    {
        try
        {
            Logger.Information("Restoring shell ({Reason})", reason);
            AppBar.RemoveAll();
            s_guard?.Restore();
        }
        catch (Exception ex)
        {
            try { Logger.Error(ex, "Shell restore failed ({Reason})", reason); } catch { /* last resort */ }
        }
    }
}
