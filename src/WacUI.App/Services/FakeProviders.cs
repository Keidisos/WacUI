using Microsoft.Extensions.Logging;
using WacUI.Core.Network;
using WacUI.Core.Power;

namespace WacUI.Services;

// Simulated providers for --fake-providers (development only): the VM has no battery, Wi-Fi
// or Bluetooth. They behave plausibly so every panel state can be checked by hand.

internal sealed class FakeBatteryService : IBatteryService
{
    public BatteryState Current { get; } = new(true, 72, false, false, TimeSpan.FromMinutes(192));

    public event EventHandler<BatteryState>? Changed
    {
        add { }
        remove { }
    }
}

internal sealed class FakeNetworkService : INetworkService
{
    public FakeNetworkService(FakeWifiService wifi)
    {
        wifi.ConnectedChanged += (_, ssid) =>
        {
            Current = ssid is null ? NetworkState.Disconnected : new NetworkState(ConnectionKind.WiFi, true, ssid, 3);
            Changed?.Invoke(this, Current);
        };
    }

    public NetworkState Current { get; private set; } = new(ConnectionKind.WiFi, true, "Maison", 3);

    public event EventHandler<NetworkState>? Changed;

    public void RequestRefresh()
    {
    }
}

internal sealed class FakeWifiService(ILogger<FakeWifiService> logger) : IWifiService
{
    private const string Password = "wacui1234";

    private readonly List<WifiNetwork> _networks =
    [
        new("Maison", 3, true, true),
        new("Livebox-5G", 4, true, false),
        new("FreeWifi_secure", 2, true, false),
        new("Café du coin", 1, false, false),
    ];

    public bool HasAdapter => true;

    public bool IsEnabled { get; private set; } = true;

    public event EventHandler? Changed;

    /// <summary>SSID now connected, or null.</summary>
    public event EventHandler<string?>? ConnectedChanged;

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task<WifiScanResult> ScanAsync()
    {
        await Task.Delay(600);
        return IsEnabled
            ? new WifiScanResult(WifiAccess.Allowed, WifiNetworks.Normalize(_networks))
            : new WifiScanResult(WifiAccess.Allowed, []);
    }

    public async Task<WifiConnectResult> ConnectAsync(WifiNetwork network, string? password)
    {
        await Task.Delay(900);
        if (network.IsSecured && network.Ssid != "Maison")
        {
            if (string.IsNullOrEmpty(password))
            {
                return WifiConnectResult.PasswordRequired;
            }

            if (password != Password)
            {
                return WifiConnectResult.InvalidPassword;
            }
        }

        for (var i = 0; i < _networks.Count; i++)
        {
            _networks[i] = _networks[i] with { IsConnected = _networks[i].Ssid == network.Ssid };
        }

        logger.LogInformation("[fake] connected to {Ssid}", network.Ssid);
        ConnectedChanged?.Invoke(this, network.Ssid);
        return WifiConnectResult.Connected;
    }

    public Task<bool> SetEnabledAsync(bool enabled)
    {
        IsEnabled = enabled;
        logger.LogInformation("[fake] Wi-Fi {State}", enabled ? "on" : "off");
        Changed?.Invoke(this, EventArgs.Empty);
        ConnectedChanged?.Invoke(this, enabled ? _networks.FirstOrDefault(n => n.IsConnected)?.Ssid : null);
        return Task.FromResult(true);
    }
}

internal sealed class FakeBluetoothService(ILogger<FakeBluetoothService> logger) : IBluetoothService
{
    public bool HasAdapter => true;

    public bool IsEnabled { get; private set; } = true;

    public event EventHandler? Changed;

    public Task InitializeAsync() => Task.CompletedTask;

    public Task<bool> SetEnabledAsync(bool enabled)
    {
        IsEnabled = enabled;
        logger.LogInformation("[fake] Bluetooth {State}", enabled ? "on" : "off");
        Changed?.Invoke(this, EventArgs.Empty);
        return Task.FromResult(true);
    }
}
