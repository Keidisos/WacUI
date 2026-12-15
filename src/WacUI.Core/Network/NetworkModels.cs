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
public sealed record NetworkState(ConnectionKind Kind, bool HasInternet, string? Name, int SignalBars)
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

public sealed record WifiNetwork(string Ssid, int SignalBars, bool IsSecured, bool IsConnected);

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

    Task<bool> SetEnabledAsync(bool enabled);
}

public interface IBluetoothService
{
    bool HasAdapter { get; }

    bool IsEnabled { get; }

    event EventHandler? Changed;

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
            })
            .OrderByDescending(n => n.IsConnected)
            .ThenByDescending(n => n.SignalBars)
            .ThenBy(n => n.Ssid, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
}
