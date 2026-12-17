namespace WacUI.Core.Network;

public enum ConnectionKind
{
    None,
    Ethernet,
    WiFi,
    Cellular,
    Other,
}

/// <param name="Name">SSID for Wi-Fi, profile name otherwise.</param>
/// <param name="SignalBars">0..4 (Wi-Fi / cellular).</param>
/// <param name="WifiSsid">
/// The Wi-Fi network the PC is joined to, even when the Internet goes through another
/// connection (Ethernet); null when not on Wi-Fi.
/// </param>
public sealed record NetworkState(ConnectionKind Kind, bool HasInternet, string? Name, int SignalBars, string? WifiSsid = null)
{
    public static NetworkState Disconnected { get; } = new(ConnectionKind.None, false, null, 0);

    public string Summary => Kind switch
    {
        ConnectionKind.None => "Non connecté",
        _ when !HasInternet => $"{KindLabel} · pas d'accès à Internet",
        ConnectionKind.WiFi => Name ?? "Wi-Fi",
        _ => $"{KindLabel} · connecté",
    };

    private string KindLabel => Kind switch
    {
        ConnectionKind.Ethernet => "Ethernet",
        ConnectionKind.WiFi => Name ?? "Wi-Fi",
        ConnectionKind.Cellular => "Cellulaire",
        _ => "Réseau",
    };
}

public interface INetworkService
{
    NetworkState Current { get; }

    /// <summary>Raised on any thread.</summary>
    event EventHandler<NetworkState>? Changed;

    /// <summary>Re-reads the connection soon (e.g. for a fresh signal level when a panel opens).</summary>
    void RequestRefresh();
}

/// <param name="IsKnown">Windows has a profile for it (joined before): it can connect without a password, and forget it.</param>
public sealed record WifiNetwork(string Ssid, int SignalBars, bool IsSecured, bool IsConnected, bool IsKnown = false);

public enum WifiAccess
{
    Allowed,

    /// <summary>Location permission refused: Windows hides nearby networks from desktop apps.</summary>
    LocationDenied,

    NoAdapter,
}

public sealed record WifiScanResult(WifiAccess Access, IReadOnlyList<WifiNetwork> Networks);

public enum WifiConnectResult
{
    Connected,
    PasswordRequired,
    InvalidPassword,

    /// <summary>The network went out of range.</summary>
    NotAvailable,

    /// <summary>The access point did not answer in time.</summary>
    TimedOut,

    /// <summary>A security Windows cannot use from here (e.g. enterprise sign-in): Settings can.</summary>
    Unsupported,

    /// <summary>Windows or the user's policy refused the connection.</summary>
    Denied,

    Failed,
}

public interface IWifiService
{
    bool HasAdapter { get; }

    bool IsEnabled { get; }

    /// <summary>Radio switched on/off or adapter appeared/disappeared (any thread).</summary>
    event EventHandler? Changed;

    Task InitializeAsync();

    Task<WifiScanResult> ScanAsync();

    Task<WifiConnectResult> ConnectAsync(WifiNetwork network, string? password);

    /// <summary>Disconnects from the current Wi-Fi network (it stays known).</summary>
    Task DisconnectAsync();

    /// <summary>Deletes Windows' profile of a known network. Returns false if Windows refused.</summary>
    Task<bool> ForgetAsync(WifiNetwork network);

    Task<bool> SetEnabledAsync(bool enabled);
}

public interface IBluetoothService
{
    bool HasAdapter { get; }

    bool IsEnabled { get; }

    event EventHandler? Changed;

    /// <summary>The paired devices, connected first.</summary>
    IReadOnlyList<BluetoothDeviceInfo> Devices { get; }

    /// <summary>A device was paired, removed, connected or disconnected (any thread).</summary>
    event EventHandler? DevicesChanged;

    Task InitializeAsync();

    Task<bool> SetEnabledAsync(bool enabled);
}

public static class WifiNetworks
{
    /// <summary>
    /// One entry per SSID (strongest signal wins), hidden networks dropped,
    /// connected network first, then by signal and name.
    /// </summary>
    public static IReadOnlyList<WifiNetwork> Normalize(IEnumerable<WifiNetwork> networks) =>
        networks
            .Where(n => !string.IsNullOrWhiteSpace(n.Ssid))
            .GroupBy(n => n.Ssid, StringComparer.Ordinal)
            .Select(g => g.OrderByDescending(n => n.IsConnected).ThenByDescending(n => n.SignalBars).First() with
            {
                IsConnected = g.Any(n => n.IsConnected),
                IsKnown = g.Any(n => n.IsKnown || n.IsConnected),
            })
            .OrderByDescending(n => n.IsConnected)
            .ThenByDescending(n => n.SignalBars)
            .ThenBy(n => n.Ssid, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
}
