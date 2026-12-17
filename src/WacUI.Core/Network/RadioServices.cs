using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using Windows.Devices.Radios;
using Windows.Devices.WiFi;
using Windows.Networking.Connectivity;
using Windows.Security.Credentials;

namespace WacUI.Core.Network;

/// <summary>On/off state of one radio kind (Windows.Devices.Radios), with change notifications.</summary>
public abstract class RadioServiceBase(ILogger logger, RadioKind kind)
{
    private Radio? _radio;
    private Task? _initialization;

    public bool HasAdapter => _radio is not null;

    public bool IsEnabled => _radio?.State == RadioState.On;

    public event EventHandler? Changed;

    protected ILogger Logger { get; } = logger;

    /// <summary>Reads the radio once; later calls (one per top bar) share the first run.</summary>
    public Task InitializeAsync() => _initialization ??= InitializeCoreAsync();

    private async Task InitializeCoreAsync()
    {
        try
        {
            var access = await Radio.RequestAccessAsync();
            if (access != RadioAccessStatus.Allowed)
            {
                Logger.LogWarning("{Kind} radio access: {Access}", kind, access);
            }

            var radios = await Radio.GetRadiosAsync();
            _radio = radios.FirstOrDefault(r => r.Kind == kind);
            if (_radio is not null)
            {
                _radio.StateChanged += (_, _) =>
                {
                    Logger.LogInformation("{Kind} radio: {State}", kind, _radio.State);
                    OnChanged();
                };
            }

            Logger.LogInformation("{Kind} radio: {State}", kind, _radio?.State.ToString() ?? "none");
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Could not read the {Kind} radio", kind);
            _radio = null;
        }

        OnChanged();
    }

    public async Task<bool> SetEnabledAsync(bool enabled)
    {
        if (_radio is null)
        {
            return false;
        }

        try
        {
            var result = await _radio.SetStateAsync(enabled ? RadioState.On : RadioState.Off);
            Logger.LogInformation("{Kind} radio set {State}: {Result}", kind, enabled ? "on" : "off", result);
            return result == RadioAccessStatus.Allowed;
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Could not switch the {Kind} radio", kind);
            return false;
        }
    }

    protected void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);
}

/// <summary>
/// Wi-Fi scan and connection (Windows.Devices.WiFi). Since Windows 11 24H2 listing networks
/// needs the location permission: it is only requested when the user opens the network list.
/// A secured network Windows has no profile for asks for its password first: connecting to it
/// without one fails in ways that do not all say a password is missing.
/// </summary>
public sealed class WifiService(ILogger<WifiService> logger)
    : RadioServiceBase(logger, RadioKind.WiFi), IWifiService
{
    private readonly Dictionary<string, WiFiAvailableNetwork> _lastScan = new(StringComparer.Ordinal);
    private WiFiAdapter? _adapter;

    public async Task<WifiScanResult> ScanAsync()
    {
        try
        {
            var access = await WiFiAdapter.RequestAccessAsync();
            if (access != WiFiAccessStatus.Allowed)
            {
                Logger.LogInformation("Wi-Fi access: {Access}", access);
                return new WifiScanResult(WifiAccess.LocationDenied, []);
            }

            _adapter ??= (await WiFiAdapter.FindAllAdaptersAsync()).FirstOrDefault();
            if (_adapter is null)
            {
                return new WifiScanResult(WifiAccess.NoAdapter, []);
            }

            await _adapter.ScanAsync();
            var connectedSsid = await GetConnectedSsidAsync(_adapter) ?? WifiConnection.CurrentSsid();
            var saved = KnownProfiles().Select(p => p.ProfileName).ToHashSet(StringComparer.Ordinal);
            var raw = _adapter.NetworkReport.AvailableNetworks;

            _lastScan.Clear();
            var networks = new List<WifiNetwork>();
            foreach (var n in raw)
            {
                if (string.IsNullOrEmpty(n.Ssid))
                {
                    continue;
                }

                if (!_lastScan.TryGetValue(n.Ssid, out var known) || n.SignalBars > known.SignalBars)
                {
                    _lastScan[n.Ssid] = n;
                }

                networks.Add(new WifiNetwork(
                    n.Ssid,
                    Math.Clamp((int)n.SignalBars, 0, 4),
                    n.SecuritySettings.NetworkAuthenticationType is not (NetworkAuthenticationType.Open80211 or NetworkAuthenticationType.None),
                    n.Ssid == connectedSsid,
                    saved.Contains(n.Ssid)));
            }

            if (networks.Count == 0 && LocationConsent.IsDenied())
            {
                return new WifiScanResult(WifiAccess.LocationDenied, []);
            }

            var result = WifiNetworks.Normalize(networks);
            Logger.LogInformation("Wi-Fi scan: {Count} network(s)", result.Count);
            return new WifiScanResult(WifiAccess.Allowed, result);
        }
        catch (UnauthorizedAccessException)
        {
            return new WifiScanResult(WifiAccess.LocationDenied, []);
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Wi-Fi scan failed");
            return new WifiScanResult(WifiAccess.NoAdapter, []);
        }
    }

    public async Task<WifiConnectResult> ConnectAsync(WifiNetwork network, string? password)
    {
        if (_adapter is null || !_lastScan.TryGetValue(network.Ssid, out var target))
        {
            return WifiConnectResult.NotAvailable;
        }

        if (string.IsNullOrEmpty(password) && network.IsSecured && !network.IsKnown)
        {
            return WifiConnectResult.PasswordRequired;
        }

        try
        {
            var result = string.IsNullOrEmpty(password)
                ? await _adapter.ConnectAsync(target, WiFiReconnectionKind.Automatic)
                : await _adapter.ConnectAsync(target, WiFiReconnectionKind.Automatic, new PasswordCredential { Password = password });

            // Never log the password, only the outcome.
            Logger.LogInformation("Wi-Fi connect to {Ssid} ({Auth}, {Known}, password {Password}): {Status}",
                network.Ssid, target.SecuritySettings.NetworkAuthenticationType, network.IsKnown ? "known" : "new",
                string.IsNullOrEmpty(password) ? "no" : "yes", result.ConnectionStatus);
            return result.ConnectionStatus switch
            {
                WiFiConnectionStatus.Success => WifiConnectResult.Connected,
                // A saved profile whose password changed: ask for the new one.
                WiFiConnectionStatus.InvalidCredential when string.IsNullOrEmpty(password) => WifiConnectResult.PasswordRequired,
                WiFiConnectionStatus.InvalidCredential => WifiConnectResult.InvalidPassword,
                WiFiConnectionStatus.NetworkNotAvailable => WifiConnectResult.NotAvailable,
                WiFiConnectionStatus.Timeout => WifiConnectResult.TimedOut,
                WiFiConnectionStatus.UnsupportedAuthenticationProtocol => WifiConnectResult.Unsupported,
                WiFiConnectionStatus.AccessRevoked => WifiConnectResult.Denied,
                _ => WifiConnectResult.Failed,
            };
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Wi-Fi connect to {Ssid} failed", network.Ssid);
            return WifiConnectResult.Failed;
        }
    }

    public Task DisconnectAsync()
    {
        try
        {
            _adapter?.Disconnect();
            Logger.LogInformation("Wi-Fi disconnected");
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Wi-Fi disconnect failed");
        }

        return Task.CompletedTask;
    }

    public async Task<bool> ForgetAsync(WifiNetwork network)
    {
        var profile = KnownProfiles().FirstOrDefault(p => p.ProfileName == network.Ssid);
        if (profile is null)
        {
            Logger.LogInformation("Wi-Fi forget {Ssid}: no profile", network.Ssid);
            return false;
        }

        // Documented WinRT first; if Windows declines it for a desktop app, the Native Wifi API.
        try
        {
            var status = await profile.TryDeleteAsync();
            Logger.LogInformation("Wi-Fi forget {Ssid}: {Status}", network.Ssid, status);
            if (status == ConnectionProfileDeleteStatus.Success)
            {
                return true;
            }
        }
        catch (Exception ex)
        {
            Logger.LogDebug(ex, "Wi-Fi forget {Ssid}: TryDeleteAsync failed", network.Ssid);
        }

        if (_adapter?.NetworkAdapter.NetworkAdapterId is not { } interfaceId)
        {
            return false;
        }

        var error = WacUI.Interop.WlanProfiles.Delete(interfaceId, profile.ProfileName);
        Logger.LogInformation("Wi-Fi forget {Ssid} through WlanDeleteProfile: error {Error}", network.Ssid, error);
        return error == 0;
    }

    /// <summary>The Wi-Fi profiles Windows keeps (named after their network by default).</summary>
    private IReadOnlyList<ConnectionProfile> KnownProfiles()
    {
        try
        {
            return NetworkInformation.GetConnectionProfiles().Where(p => p.IsWlanConnectionProfile).ToList();
        }
        catch (Exception ex)
        {
            Logger.LogDebug(ex, "Wi-Fi: could not read the saved profiles");
            return [];
        }
    }

    private static async Task<string?> GetConnectedSsidAsync(WiFiAdapter adapter)
    {
        try
        {
            var profile = await adapter.NetworkAdapter.GetConnectedProfileAsync();
            return profile?.WlanConnectionProfileDetails?.GetConnectedSsid();
        }
        catch (Exception)
        {
            return null;
        }
    }
}

/// <summary>Reads (never writes) the location privacy switches, to explain an empty Wi-Fi list.</summary>
internal static class LocationConsent
{
    private const string Path = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location";

    public static bool IsDenied() =>
        IsDeny(Registry.LocalMachine, Path)
        || IsDeny(Registry.CurrentUser, Path)
        || IsDeny(Registry.CurrentUser, Path + @"\NonPackaged");

    private static bool IsDeny(RegistryKey root, string path)
    {
        using var key = root.OpenSubKey(path);
        return string.Equals(key?.GetValue("Value") as string, "Deny", StringComparison.OrdinalIgnoreCase);
    }
}
