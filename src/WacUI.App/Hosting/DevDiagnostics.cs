#if DEBUG
using System.Windows.Threading;
using Serilog;

namespace WacUI.Hosting;

/// <summary>
/// Debug-only switches used to verify the crash safety net:
///   --simulate-crash=ui      exception on the UI thread (Dispatcher handler)
///   --simulate-crash=thread  exception on a background thread (AppDomain handler)
/// </summary>
internal static class DevDiagnostics
{
    private const string SimulateCrashPrefix = "--simulate-crash=";

    public static void Apply(string[] args, Dispatcher dispatcher)
    {
        var mode = args
            .FirstOrDefault(a => a.StartsWith(SimulateCrashPrefix, StringComparison.OrdinalIgnoreCase))?
            [SimulateCrashPrefix.Length..];

        switch (mode)
        {
            case "ui":
                Log.ForContext(typeof(DevDiagnostics)).Warning("Simulating a UI-thread crash");
                dispatcher.BeginInvoke(
                    new Action(() => throw new InvalidOperationException("Simulated UI-thread crash")),
                    DispatcherPriority.ApplicationIdle,
                    Array.Empty<object>());
                break;
            case "thread":
                Log.ForContext(typeof(DevDiagnostics)).Warning("Simulating a background-thread crash");
                new Thread(() => throw new InvalidOperationException("Simulated background-thread crash"))
                {
                    IsBackground = true,
                }.Start();
                break;
        }
    }
}
#endif
