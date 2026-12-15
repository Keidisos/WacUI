using System.Diagnostics;
using System.Windows;
using Microsoft.Extensions.Logging;

namespace WacUI.Services;

/// <summary>Quitting and restarting WacUI from its menu or settings window.</summary>
public sealed class AppLifetime(ILogger<AppLifetime> logger)
{
    /// <summary>Given to the new process: it waits for this one to exit (single instance).</summary>
    public const string RestartedArgument = "--restarted";

    // One-shot debug switches that must not run again after a restart.
    private static readonly string[] OneShotPrefixes = [RestartedArgument, "--simulate-crash", "--open-", "--launchpad-cycle"];

    public void Quit(string from)
    {
        logger.LogInformation("Quit requested from {Origin}", from);
        Application.Current.Shutdown();
    }

    /// <summary>
    /// Starts a new WacUI (same arguments), which waits for this one to exit, then exits. The
    /// Windows taskbar is restored on the way out as usual, and hidden again by the new process.
    /// </summary>
    public void Restart(string from)
    {
        var exe = Environment.ProcessPath;
        if (exe is null)
        {
            logger.LogWarning("Restart requested from {Origin}, but the executable path is unknown", from);
            return;
        }

        var start = new ProcessStartInfo(exe) { UseShellExecute = false };
        foreach (var arg in Environment.GetCommandLineArgs().Skip(1)
                     .Where(a => !OneShotPrefixes.Any(p => a.StartsWith(p, StringComparison.OrdinalIgnoreCase))))
        {
            start.ArgumentList.Add(arg);
        }

        start.ArgumentList.Add(RestartedArgument);
        try
        {
            var process = Process.Start(start);
            logger.LogInformation("Restart requested from {Origin}: new instance started (PID {Pid})", from, process?.Id);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not start a new instance; WacUI keeps running");
            return;
        }

        Application.Current.Shutdown();
    }
}
