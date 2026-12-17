using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WacUI.Core.Network;
using WacUI.Services;

namespace WacUI.ViewModels;

public sealed partial class WifiNetworkItem(WifiNetwork network) : ObservableObject
{
    [ObservableProperty]
    private bool _isConnecting;

    /// <summary>Password entry shown under the network.</summary>
    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    private string? _error;

    public WifiNetwork Network { get; } = network;

    public string Ssid => Network.Ssid;

    public string SignalGlyph { get; } = StatusGlyphs.ForWifi(network.SignalBars);

    public bool IsSecured => Network.IsSecured;

    public bool IsConnected => Network.IsConnected;

    /// <summary>Windows knows it (joined before): no password needed, and it can be forgotten.</summary>
    public bool IsKnown => Network.IsKnown;
}

public enum WifiListState
{
    Hidden,
    Scanning,
    Ready,
    Empty,
    LocationDenied,
}

/// <summary>Network item: connection icon in the bar; Wi-Fi and Ethernet in its panel.</summary>
public sealed partial class NetworkViewModel : ObservableObject, IDisposable
{
    private readonly INetworkService _network;
    private readonly IWifiService _wifi;
    private readonly SettingsLauncher _settings;
    private readonly ILogger<NetworkViewModel> _logger;
    private readonly Action _unsubscribe;
    private bool _applying;
    private int _scanGeneration;
    private bool _active;

    /// <summary>
    /// A network just joined from here: Windows takes a few seconds to report it (address,
    /// profile), so the list shows it connected meanwhile.
    /// </summary>
    private (string Ssid, DateTime Until)? _joining;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private NetworkState _state = NetworkState.Disconnected;

    [ObservableProperty]
    private bool _hasWifi;

    [ObservableProperty]
    private bool _isWifiEnabled;

    [ObservableProperty]
    private WifiListState _listState = WifiListState.Hidden;

    public NetworkViewModel(
        INetworkService network,
        IWifiService wifi,
        SettingsLauncher settings,
        ILogger<NetworkViewModel> logger)
    {
        _network = network;
        _wifi = wifi;
        _settings = settings;
        _logger = logger;

        State = network.Current;
        EventHandler<NetworkState> onNetwork = (_, state) => OnUi(() => State = state);
        EventHandler onWifi = (_, _) => OnUi(ApplyRadios);
        network.Changed += onNetwork;
        wifi.Changed += onWifi;
        _unsubscribe = () =>
        {
            network.Changed -= onNetwork;
            wifi.Changed -= onWifi;
        };
    }

    public void Dispose() => _unsubscribe();

    public ObservableCollection<WifiNetworkItem> Networks { get; } = [];

    public string IconGlyph => StatusGlyphs.ForConnection(State);

    /// <summary>Wi-Fi icons draw the full fan faintly behind the current level, like Windows.</summary>
    public bool ShowSignalBackdrop => State.Kind is ConnectionKind.WiFi or ConnectionKind.Cellular;

    public bool IsEthernet => State.Kind == ConnectionKind.Ethernet;

    public string Tooltip => State.Summary;

    public string EthernetStatus => State.HasInternet ? "Connecté" : "Connecté, sans Internet";

    /// <summary>Starts the Wi-Fi radio service (call once on the UI thread).</summary>
    public async Task InitializeAsync()
    {
        await _wifi.InitializeAsync();
        ApplyRadios();
    }

    partial void OnStateChanged(NetworkState? oldValue, NetworkState newValue)
    {
        OnPropertyChanged(nameof(IconGlyph));
        OnPropertyChanged(nameof(ShowSignalBackdrop));
        OnPropertyChanged(nameof(IsEthernet));
        OnPropertyChanged(nameof(Tooltip));
        OnPropertyChanged(nameof(EthernetStatus));
        if (newValue.WifiSsid == _joining?.Ssid)
        {
            _joining = null;
        }

        // Joined or left a Wi-Fi network (here or elsewhere): the list shows it.
        if (_active && oldValue?.WifiSsid != newValue.WifiSsid)
        {
            _ = ScanAsync();
        }
    }

    partial void OnIsOpenChanged(bool value) => SetActive(value);

    /// <summary>
    /// The panel is shown (its own popup, or the Wi-Fi page of the control centre): refresh and scan;
    /// hidden: fold the password entries.
    /// </summary>
    public void SetActive(bool active)
    {
        _active = active;
        if (active)
        {
            _network.RequestRefresh();
            _ = ScanAsync();
        }
        else
        {
            foreach (var item in Networks)
            {
                item.IsExpanded = false;
                item.Error = null;
            }
        }
    }

    partial void OnIsWifiEnabledChanged(bool value)
    {
        if (!_applying)
        {
            _ = SetWifiAsync(value);
        }
    }

    [RelayCommand]
    private async Task Connect(WifiNetworkItem item)
    {
        if (item.IsConnected || item.IsConnecting)
        {
            return;
        }

        await ConnectAsync(item, null);
    }

    /// <summary>Called by the panel with the typed password (kept out of bindings).</summary>
    public Task ConnectWithPasswordAsync(WifiNetworkItem item, string password) => ConnectAsync(item, password);

    [RelayCommand]
    private async Task Disconnect(WifiNetworkItem item)
    {
        if (!item.IsConnected)
        {
            return;
        }

        item.IsConnecting = true;
        _joining = null;
        await _wifi.DisconnectAsync();
        item.IsConnecting = false;
        await ScanAsync();
    }

    [RelayCommand]
    private async Task Forget(WifiNetworkItem item)
    {
        if (!item.IsKnown)
        {
            return;
        }

        item.Error = null;
        if (await _wifi.ForgetAsync(item.Network))
        {
            await ScanAsync();
        }
        else
        {
            item.Error = "Windows a refusé d'oublier ce réseau. Utilisez les réglages Wi-Fi.";
        }
    }

    [RelayCommand]
    private void CancelPassword(WifiNetworkItem item)
    {
        item.IsExpanded = false;
        item.Error = null;
    }

    [RelayCommand]
    private void OpenSettings(string uri)
    {
        IsOpen = false;
        _settings.Open(uri);
    }

    private async Task ConnectAsync(WifiNetworkItem item, string? password)
    {
        item.IsConnecting = true;
        item.Error = null;
        var result = await _wifi.ConnectAsync(item.Network, password);
        item.IsConnecting = false;

        switch (result)
        {
            case WifiConnectResult.Connected:
                item.IsExpanded = false;
                _joining = (item.Ssid, DateTime.UtcNow.AddSeconds(20));
                await ScanAsync();
                break;
            case WifiConnectResult.PasswordRequired:
                item.IsExpanded = true;
                break;
            case WifiConnectResult.InvalidPassword:
                item.IsExpanded = true;
                item.Error = "Mot de passe incorrect.";
                break;
            case WifiConnectResult.NotAvailable:
                item.Error = "Réseau hors de portée.";
                break;
            case WifiConnectResult.TimedOut:
                item.Error = "Le réseau ne répond pas. Réessayez.";
                break;
            case WifiConnectResult.Unsupported:
                item.Error = "Ce réseau demande une connexion que WacUI ne gère pas : utilisez les réglages Wi-Fi.";
                break;
            case WifiConnectResult.Denied:
                item.Error = "Windows a refusé la connexion.";
                break;
            default:
                item.Error = "Connexion impossible.";
                break;
        }
    }

    private async Task SetWifiAsync(bool enabled)
    {
        await _wifi.SetEnabledAsync(enabled);
        if (_active)
        {
            await ScanAsync();
        }
    }

    private async Task ScanAsync()
    {
        if (!_wifi.HasAdapter || !_wifi.IsEnabled)
        {
            Networks.Clear();
            ListState = WifiListState.Hidden;
            return;
        }

        var generation = ++_scanGeneration;
        if (Networks.Count == 0)
        {
            ListState = WifiListState.Scanning;
        }

        var result = await _wifi.ScanAsync();
        if (generation != _scanGeneration)
        {
            return;
        }

        if (result.Access == WifiAccess.LocationDenied)
        {
            _logger.LogInformation("Wi-Fi list unavailable: location permission denied");
            Networks.Clear();
            ListState = WifiListState.LocationDenied;
            return;
        }

        var networks = result.Networks;
        if (_joining is { } joining)
        {
            if (DateTime.UtcNow > joining.Until || networks.Any(n => n.IsConnected && n.Ssid == joining.Ssid))
            {
                _joining = null;
            }
            else
            {
                networks = WifiNetworks.Normalize(
                    networks.Select(n => n with { IsConnected = n.Ssid == joining.Ssid, IsKnown = n.IsKnown || n.Ssid == joining.Ssid }));
            }
        }

        // Keep the expanded/password state of networks still in range.
        var previous = Networks.ToDictionary(n => n.Ssid);
        Networks.Clear();
        foreach (var network in networks)
        {
            var item = new WifiNetworkItem(network);
            if (previous.TryGetValue(network.Ssid, out var old) && !network.IsConnected)
            {
                item.IsExpanded = old.IsExpanded;
                item.Error = old.Error;
            }

            Networks.Add(item);
        }

        ListState = Networks.Count == 0 ? WifiListState.Empty : WifiListState.Ready;
    }

    private void ApplyRadios()
    {
        _applying = true;
        try
        {
            HasWifi = _wifi.HasAdapter;
            IsWifiEnabled = _wifi.IsEnabled;
        }
        finally
        {
            _applying = false;
        }

        if (!HasWifi || !IsWifiEnabled)
        {
            Networks.Clear();
            ListState = WifiListState.Hidden;
        }
    }

    private static void OnUi(Action action) => Application.Current?.Dispatcher.BeginInvoke(action);
}
