using Microsoft.Extensions.Logging;
using WacUI.Core.Common;
using Windows.Networking.Connectivity;

namespace WacUI.Core.Network;

/// <summary>Current connection (kind, name, Internet access, signal) from NetworkInformation, event-driven.</summary>
public sealed class NetworkService : INetworkService, IDisposable
{
    private const uint IanaEthernet = 6;
    private const uint IanaWifi = 71;

    private readonly ILogger<NetworkService> _logger;
    private readonly object _gate = new();
    private readonly CoalescedAction _refresh;
    private NetworkState _current = NetworkState.Disconnected;

    public NetworkService(ILogger<NetworkService> logger)
    {
        _logger = logger;
        _refresh = new CoalescedAction(Refresh, TimeSpan.FromMilliseconds(300));
        NetworkInformation.NetworkStatusChanged += OnNetworkStatusChanged;
        Refresh();
    }

    public NetworkState Current
    {
        get { lock (_gate) { return _current; } }
    }

    public event EventHandler<NetworkState>? Changed;

    /// <summary>Re-reads the connection (e.g. when the network panel opens, for a fresh signal level).</summary>
    public void RequestRefresh() => _refresh.Request();

    public void Dispose() => NetworkInformation.NetworkStatusChanged -= OnNetworkStatusChanged;

    private void OnNetworkStatusChanged(object sender) => _refresh.Request();

    private void Refresh()
    {
        NetworkState state;
        try
        {
            state = Read();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read the network status");
            state = NetworkState.Disconnected;
        }

        lock (_gate)
        {
            if (state == _current)
            {
                return;
            }

            _current = state;
        }

        _logger.LogInformation("Network: {Kind}, {Name}, Internet {Internet}, {Bars} bar(s), Wi-Fi {Wifi}",
            state.Kind, state.Name, state.HasInternet, state.SignalBars, state.WifiSsid ?? "(none)");
        Changed?.Invoke(this, state);
    }

    private static NetworkState Read()
    {
        var wifiSsid = WifiConnection.CurrentSsid();
        var profile = NetworkInformation.GetInternetConnectionProfile()
            ?? NetworkInformation.GetConnectionProfiles()
                .FirstOrDefault(p => p.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None);
        if (profile is null)
        {
            return NetworkState.Disconnected with { WifiSsid = wifiSsid };
        }

        var level = profile.GetNetworkConnectivityLevel();
        if (level == NetworkConnectivityLevel.None)
        {
            return NetworkState.Disconnected with { WifiSsid = wifiSsid };
        }

        var kind = profile.IsWlanConnectionProfile ? ConnectionKind.WiFi
            : profile.IsWwanConnectionProfile ? ConnectionKind.Cellular
            : profile.NetworkAdapter?.IanaInterfaceType switch
            {
                IanaEthernet => ConnectionKind.Ethernet,
                IanaWifi => ConnectionKind.WiFi,
                _ => ConnectionKind.Other,
            };

        string? name = profile.ProfileName;
        if (kind == ConnectionKind.WiFi)
        {
            // The SSID may be hidden without the location permission: fall back to the profile name.
            var ssid = WifiConnection.SsidOf(profile);
            if (!string.IsNullOrEmpty(ssid))
            {
                name = ssid;
            }

            wifiSsid ??= name;
        }

        var bars = kind is ConnectionKind.WiFi or ConnectionKind.Cellular
            ? Math.Clamp((int)(profile.GetSignalBars() ?? 0), 0, 4)
            : 0;

        return new NetworkState(kind, level == NetworkConnectivityLevel.InternetAccess, name, bars, wifiSsid);
    }
}

/// <summary>The Wi-Fi network the PC is joined to, whichever connection carries the Internet.</summary>
internal static class WifiConnection
{
    /// <summary>SSID of the joined Wi-Fi network (its profile name if Windows hides the SSID); null if none.</summary>
    public static string? CurrentSsid()
    {
        try
        {
            var profile = NetworkInformation.GetConnectionProfiles()
                .FirstOrDefault(p => p.IsWlanConnectionProfile && p.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None);
            if (profile is null)
            {
                return null;
            }

            var ssid = SsidOf(profile);
            return string.IsNullOrEmpty(ssid) ? profile.ProfileName : ssid;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static string? SsidOf(ConnectionProfile profile)
    {
        try
        {
            return profile.WlanConnectionProfileDetails?.GetConnectedSsid();
        }
        catch (Exception)
        {
            return null;
        }
    }
}
