using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Extensions.Logging;
using WacUI.Core.Display;
using WacUI.Core.Media;
using WacUI.Core.Network;
using WacUI.Core.Power;

namespace WacUI.Services;

// Simulated providers for --fake-providers (development only): the VM has no battery, Wi-Fi,
// Bluetooth, adjustable brightness or media player. They behave plausibly so every panel state can be checked by hand.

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
            Current = ssid is null ? NetworkState.Disconnected : new NetworkState(ConnectionKind.WiFi, true, ssid, 3, ssid);
            Changed?.Invoke(this, Current);
        };
    }

    public NetworkState Current { get; private set; } = new(ConnectionKind.WiFi, true, "Maison", 3, "Maison");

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
        new("Maison", 3, true, true, true),
        new("Livebox-5G", 4, true, false),
        new("FreeWifi_secure", 2, true, false, true),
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
        if (network.IsSecured && !network.IsKnown)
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
            var target = _networks[i].Ssid == network.Ssid;
            _networks[i] = _networks[i] with { IsConnected = target, IsKnown = _networks[i].IsKnown || target };
        }

        logger.LogInformation("[fake] connected to {Ssid}", network.Ssid);
        ConnectedChanged?.Invoke(this, network.Ssid);
        return WifiConnectResult.Connected;
    }

    public Task DisconnectAsync()
    {
        for (var i = 0; i < _networks.Count; i++)
        {
            _networks[i] = _networks[i] with { IsConnected = false };
        }

        logger.LogInformation("[fake] Wi-Fi disconnected");
        ConnectedChanged?.Invoke(this, null);
        return Task.CompletedTask;
    }

    public Task<bool> ForgetAsync(WifiNetwork network)
    {
        var index = _networks.FindIndex(n => n.Ssid == network.Ssid);
        if (index < 0 || !_networks[index].IsKnown)
        {
            return Task.FromResult(false);
        }

        var wasConnected = _networks[index].IsConnected;
        _networks[index] = _networks[index] with { IsKnown = false, IsConnected = false };
        logger.LogInformation("[fake] forgot {Ssid}", network.Ssid);
        if (wasConnected)
        {
            ConnectedChanged?.Invoke(this, null);
        }

        return Task.FromResult(true);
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

/// <summary>A radio that switches, and four paired devices (two connected).</summary>
internal sealed class FakeBluetoothService(ILogger<FakeBluetoothService> logger) : IBluetoothService
{
    public bool HasAdapter => true;

    public bool IsEnabled { get; private set; } = true;

    public IReadOnlyList<BluetoothDeviceInfo> Devices { get; } = BluetoothDevices.Merge(
    [
        ("a", new BluetoothDeviceInfo("a", "AirPods Pro", true, BluetoothDeviceKind.Audio)),
        ("b", new BluetoothDeviceInfo("b", "MX Master 3S", true, BluetoothDeviceKind.Mouse)),
        ("c", new BluetoothDeviceInfo("c", "Clavier Keychron K3", false, BluetoothDeviceKind.Keyboard)),
        ("d", new BluetoothDeviceInfo("d", "Pixel 8", false, BluetoothDeviceKind.Phone)),
    ]);

    public event EventHandler? Changed;

    public event EventHandler? DevicesChanged
    {
        add { }
        remove { }
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task<bool> SetEnabledAsync(bool enabled)
    {
        IsEnabled = enabled;
        logger.LogInformation("[fake] Bluetooth {State}", enabled ? "on" : "off");
        Changed?.Invoke(this, EventArgs.Empty);
        return Task.FromResult(true);
    }
}

/// <summary>Two monitors, each with its own brightness.</summary>
internal sealed class FakeBrightnessService(ILogger<FakeBrightnessService> logger) : IBrightnessService
{
    public bool IsSupported => true;

    public IReadOnlyList<DisplayBrightness> Displays { get; private set; } =
    [
        new(@"\\.\DISPLAY1#0", "DELL U2720Q", 70),
        new(@"\\.\DISPLAY2#0", "LG ULTRAGEAR", 45),
    ];

    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    public void Refresh()
    {
    }

    public void Set(string id, double percent)
    {
        Displays = [.. Displays.Select(d => d.Id == id ? d with { Percent = percent } : d)];
        logger.LogDebug("[fake] Brightness of {Display}: {Percent} %", id, Math.Round(percent));
    }
}

/// <summary>Three tracks with drawn covers; play/pause, previous and next work.</summary>
internal sealed class FakeMediaService : IMediaService
{
    private static readonly (string Title, string Artist, Color From, Color To)[] Tracks =
    [
        ("Lumière d'hiver", "Les Fenêtres Ouvertes", Color.FromRgb(0xFF, 0x6F, 0xA8), Color.FromRgb(0x6E, 0x8B, 0xFF)),
        ("Barre de menus", "Dock & Launchpad", Color.FromRgb(0x5C, 0xE1, 0xFF), Color.FromRgb(0x30, 0xA4, 0x6C)),
        ("Verre dépoli", "Acrylic", Color.FromRgb(0xFF, 0xB3, 0x47), Color.FromRgb(0xB3, 0x6B, 0xFF)),
    ];

    private readonly ILogger<FakeMediaService> _logger;
    private readonly byte[][] _covers;
    private int _index;
    private bool _playing = true;

    public FakeMediaService(ILogger<FakeMediaService> logger)
    {
        _logger = logger;
        _covers = Tracks.Select(t => Cover(t.From, t.To)).ToArray();
        Current = State();
    }

    public MediaState Current { get; private set; }

    public event EventHandler<MediaState>? Changed;

    public Task InitializeAsync() => Task.CompletedTask;

    public Task PlayPauseAsync()
    {
        _playing = !_playing;
        return Publish();
    }

    public Task PreviousAsync()
    {
        _index = (_index + Tracks.Length - 1) % Tracks.Length;
        return Publish();
    }

    public Task NextAsync()
    {
        _index = (_index + 1) % Tracks.Length;
        return Publish();
    }

    private Task Publish()
    {
        Current = State();
        _logger.LogInformation("[fake] Media: {Title}, {State}", Current.Title, _playing ? "playing" : "paused");
        Changed?.Invoke(this, Current);
        return Task.CompletedTask;
    }

    private MediaState State()
    {
        var track = Tracks[_index];
        return new MediaState(true, track.Title, track.Artist, "WacUI.FakePlayer", _playing, true, true, true, _covers[_index]);
    }

    /// <summary>A diagonal gradient as PNG bytes, like the cover art an app gives Windows.</summary>
    private static byte[] Cover(Color from, Color to)
    {
        const int size = 96;
        var pixels = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var t = (x + y) / (2.0 * (size - 1));
                var i = ((y * size) + x) * 4;
                pixels[i] = (byte)(from.B + ((to.B - from.B) * t));
                pixels[i + 1] = (byte)(from.G + ((to.G - from.G) * t));
                pixels[i + 2] = (byte)(from.R + ((to.R - from.R) * t));
                pixels[i + 3] = 0xFF;
            }
        }

        var bitmap = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
