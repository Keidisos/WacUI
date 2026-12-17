using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace WacUI.Services;

/// <summary>Opens pages of the Windows Settings app (ms-settings: URIs).</summary>
public sealed class SettingsLauncher(ILogger<SettingsLauncher> logger)
{
    public const string Sound = "ms-settings:sound";
    public const string Network = "ms-settings:network";
    public const string Wifi = "ms-settings:network-wifi";
    public const string Bluetooth = "ms-settings:bluetooth";
    public const string LocationPrivacy = "ms-settings:privacy-location";
    public const string Power = "ms-settings:powersleep";
    public const string Notifications = "ms-settings:notifications";
    public const string NotificationsPrivacy = "ms-settings:privacy-notifications";
    public const string Display = "ms-settings:display";

    /// <summary>A Settings page was opened: the menus of the bar close.</summary>
    public event EventHandler? Opened;

    public void Open(string uri)
    {
        // Only Settings pages: this must never become a way to start anything else.
        if (!uri.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning("Refused to open {Uri}: not a Settings page", uri);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose();
            logger.LogInformation("Opened {Uri}", uri);
            Opened?.Invoke(this, EventArgs.Empty);
        }
        catch (Win32Exception ex)
        {
            logger.LogWarning(ex, "Could not open {Uri}", uri);
        }
    }
}
