using System.IO;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace WacUI.Services;

/// <summary>
/// "Start WacUI with Windows": a value under HKCU\...\CurrentVersion\Run, written only when
/// the user turns the option on, removed when they turn it off.
/// </summary>
public sealed class AutoStartService(ILogger<AutoStartService> logger)
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "WacUI";

    public bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string;
        }
    }

    /// <summary>Turns auto-start on or off. Returns false (and logs) if the registry refused.</summary>
    public bool Set(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled)
            {
                var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Unknown executable path.");
                key.SetValue(ValueName, $"\"{exe}\"");
                logger.LogInformation("WacUI will start with Windows ({Path})", exe);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                logger.LogInformation("WacUI will no longer start with Windows");
            }

            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException or InvalidOperationException)
        {
            logger.LogWarning(ex, "Could not change the start-up setting");
            return false;
        }
    }
}
