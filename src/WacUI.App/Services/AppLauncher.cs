using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Microsoft.Extensions.Logging;
using WacUI.Core.Dock;

namespace WacUI.Services;

/// <summary>Starts applications the way Explorer would (ShellExecute), from pins or running apps.</summary>
public sealed class AppLauncher(ILogger<AppLauncher> logger)
{
    public bool Launch(PinnedApp pin)
    {
        // The shortcut keeps every setting (arguments, working folder, run as...). If it was
        // deleted, fall back to what it pointed to.
        if (File.Exists(pin.LaunchPath) || pin.LaunchPath.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            return Start(pin.LaunchPath, pin.LaunchPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? pin.Arguments : null);
        }

        if (pin.AppUserModelId is not null)
        {
            return Start($@"shell:AppsFolder\{pin.AppUserModelId}", null);
        }

        if (pin.TargetPath is not null && File.Exists(pin.TargetPath))
        {
            return Start(pin.TargetPath, pin.Arguments);
        }

        logger.LogWarning("Cannot launch {Name}: {Path} no longer exists", pin.Name, pin.LaunchPath);
        return false;
    }

    /// <summary>"New window" for an app that is not pinned.</summary>
    public bool Launch(AppKey key)
    {
        if (key.ExePath is not null && File.Exists(key.ExePath) && !key.ExePath.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase))
        {
            return Start(key.ExePath, null);
        }

        return key.AppUserModelId is not null && Start($@"shell:AppsFolder\{key.AppUserModelId}", null);
    }

    public bool Open(string target) => Start(target, null);

    /// <summary>
    /// "Run as administrator": ShellExecute's runas verb, so Windows shows its own consent
    /// prompt. WacUI itself stays unelevated; a declined prompt is only logged.
    /// </summary>
    public bool RunAsAdministrator(string target, string? arguments)
    {
        try
        {
            var info = new ProcessStartInfo(target) { UseShellExecute = true, Verb = "runas" };
            if (!string.IsNullOrEmpty(arguments))
            {
                info.Arguments = arguments;
            }

            Process.Start(info)?.Dispose();
            logger.LogInformation("Launched {Target} as administrator", target);
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) // ERROR_CANCELLED
        {
            logger.LogInformation("Run as administrator of {Target} declined at the prompt", target);
            return false;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            logger.LogWarning(ex, "Could not launch {Target} as administrator", target);
            return false;
        }
    }

    private bool Start(string target, string? arguments)
    {
        try
        {
            var info = new ProcessStartInfo(target) { UseShellExecute = true };
            if (!string.IsNullOrEmpty(arguments))
            {
                info.Arguments = arguments;
            }

            Process.Start(info)?.Dispose();
            logger.LogInformation("Launched {Target}", target);
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            logger.LogWarning(ex, "Could not launch {Target}", target);
            return false;
        }
    }
}
