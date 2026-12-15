using Serilog;
using WacUI.Core.Taskbar;

namespace WacUI.Hosting;

/// <summary>
/// Process-wide safety net: whatever happens, the Windows taskbar gets restored.
/// The UI-thread handler (Dispatcher) and SessionEnding live in <see cref="App"/>.
/// </summary>
internal static class CrashHandlers
{
    // Resolved on each use: binds to Log.Logger as configured at that moment.
    private static ILogger Logger => Log.ForContext(typeof(CrashHandlers));
    private static ITaskbarGuard? s_guard;

    public static void Install(ITaskbarGuard guard)
    {
        s_guard = guard;

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Logger.Fatal(e.ExceptionObject as Exception,
                "Unhandled exception (terminating: {IsTerminating})", e.IsTerminating);
            RestoreTaskbar("AppDomain.UnhandledException");
            Log.CloseAndFlush();
        };

        // Not fatal in .NET: log it so background failures are visible, keep running.
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Logger.Error(e.Exception, "Unobserved task exception");
            e.SetObserved();
        };
    }

    /// <summary>Never throws.</summary>
    public static void RestoreTaskbar(string reason)
    {
        try
        {
            Logger.Information("Restoring taskbar ({Reason})", reason);
            s_guard?.Restore();
        }
        catch (Exception ex)
        {
            try { Logger.Error(ex, "Taskbar restore failed ({Reason})", reason); } catch { /* last resort */ }
        }
    }
}
