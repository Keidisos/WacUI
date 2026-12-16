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

internal sealed class FakeBrightnessService(ILogger<FakeBrightnessService> logger) : IBrightnessService
{
    public bool IsSupported => true;

    public double Percent { get; private set; } = 70;

    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    public void Refresh()
    {
    }

    public void Set(double percent)
    {
        Percent = percent;
        logger.LogDebug("[fake] Brightness {Percent} %", Math.Round(percent));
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
