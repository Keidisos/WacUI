using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using WacUI.Core.Display;
using WacUI.Core.Media;
using WacUI.Core.Network;
using WacUI.Core.Notifications;
using WacUI.Services;

namespace WacUI.ViewModels;

public enum ControlCenterPage
{
    Main,
    Network,
    Bluetooth,
    Sound,
}

/// <summary>The brightness slider of one display.</summary>
public sealed partial class DisplayBrightnessItem(string id, string name, double percent, Action<string, double> set) : ObservableObject
{
    private bool _applying;

    [ObservableProperty]
    private double _percent = percent;

    public string Id { get; } = id;

    public string Name { get; } = name;

    /// <summary>A value read from the display: shown, not sent back.</summary>
    public void Show(double percent)
    {
        _applying = true;
        try
        {
            Percent = Math.Round(percent);
        }
        finally
        {
            _applying = false;
        }
    }

    partial void OnPercentChanged(double value)
    {
        if (!_applying)
        {
            set(Id, value);
        }
    }
}

/// <summary>
/// The control centre, as on macOS: Wi-Fi, Bluetooth, focus, display brightness,
/// sound and what is playing in one panel. Its tiles open the full Wi-Fi, Bluetooth and sound
/// panels as pages (the same view models as the bar icons, which it replaces by default).
/// </summary>
public sealed partial class ControlCenterViewModel : ObservableObject, IDisposable
{
    private readonly IBrightnessService _brightness;
    private readonly IMediaService _mediaService;
    private readonly IDoNotDisturbService _doNotDisturb;
    private readonly SettingsLauncher _settings;
    private readonly ILogger<ControlCenterViewModel> _logger;
    private readonly Action _unsubscribe;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private ControlCenterPage _page;

    [ObservableProperty]
    private bool _hasBrightness;

    /// <summary>Several displays: each slider is labelled with its display's name.</summary>
    [ObservableProperty]
    private bool _showDisplayNames;

    [ObservableProperty]
    private MediaState _media = MediaState.None;

    [ObservableProperty]
    private ImageSource? _mediaArt;

    [ObservableProperty]
    private bool _isDoNotDisturbOn;

    public ControlCenterViewModel(
        NetworkViewModel network,
        BluetoothViewModel bluetooth,
        SoundViewModel sound,
        IBrightnessService brightness,
        IMediaService media,
        IDoNotDisturbService doNotDisturb,
        SettingsLauncher settings,
        ILogger<ControlCenterViewModel> logger)
    {
        Network = network;
        Bluetooth = bluetooth;
        Sound = sound;
        _brightness = brightness;
        _mediaService = media;
        _doNotDisturb = doNotDisturb;
        IsDoNotDisturbOn = doNotDisturb.IsOn;
        _settings = settings;
        _logger = logger;

        ApplyBrightness();
        ApplyMedia(media.Current);

        PropertyChangedEventHandler onNetwork = (_, e) =>
        {
            if (e.PropertyName is nameof(NetworkViewModel.State) or nameof(NetworkViewModel.IsWifiEnabled) or nameof(NetworkViewModel.HasWifi))
            {
                OnPropertyChanged(nameof(NetworkTitle));
                OnPropertyChanged(nameof(NetworkStatus));
                OnPropertyChanged(nameof(IsConnected));
            }
        };
        EventHandler onBrightness = (_, _) => Application.Current?.Dispatcher.BeginInvoke(ApplyBrightness);
        EventHandler<MediaState> onMedia = (_, state) => Application.Current?.Dispatcher.BeginInvoke(() => ApplyMedia(state));
        EventHandler onDoNotDisturb = (_, _) => Application.Current?.Dispatcher.BeginInvoke(() => IsDoNotDisturbOn = _doNotDisturb.IsOn);

        network.PropertyChanged += onNetwork;
        brightness.Changed += onBrightness;
        media.Changed += onMedia;
        doNotDisturb.Changed += onDoNotDisturb;
        _unsubscribe = () =>
        {
            network.PropertyChanged -= onNetwork;
            brightness.Changed -= onBrightness;
            media.Changed -= onMedia;
            doNotDisturb.Changed -= onDoNotDisturb;
        };
    }

    public NetworkViewModel Network { get; }

    public BluetoothViewModel Bluetooth { get; }

    public SoundViewModel Sound { get; }

    /// <summary>One brightness slider per display that allows it.</summary>
    public ObservableCollection<DisplayBrightnessItem> Displays { get; } = [];

    public string NetworkTitle => Network.HasWifi ? "Wi-Fi" : Network.IsEthernet ? "Ethernet" : "Réseau";

    public string NetworkStatus
    {
        get
        {
            var state = Network.State;
            if (Network.HasWifi && !Network.IsWifiEnabled && state.Kind != ConnectionKind.Ethernet)
            {
                return "Désactivé";
            }

            // The Wi-Fi tile names the Wi-Fi network joined, even when Ethernet carries the Internet.
            if (Network.HasWifi && !string.IsNullOrEmpty(state.WifiSsid))
            {
                return state.WifiSsid;
            }

            return state.Kind switch
            {
                ConnectionKind.None => "Non connecté",
                ConnectionKind.Ethernet when Network.HasWifi => "Ethernet",
                ConnectionKind.Ethernet => Network.EthernetStatus,
                _ => string.IsNullOrEmpty(state.Name) ? "Connecté" : state.Name,
            };
        }
    }

    public bool IsConnected => Network.State.Kind != ConnectionKind.None || !string.IsNullOrEmpty(Network.State.WifiSsid);

    public bool IsMainPage => Page == ControlCenterPage.Main;

    public void Dispose() => _unsubscribe();

    /// <summary>Starts following what is playing (call once on the UI thread).</summary>
    public Task InitializeAsync() => _mediaService.InitializeAsync();

    partial void OnIsOpenChanged(bool value)
    {
        if (value)
        {
            Page = ControlCenterPage.Main;
            // Monitors may have been plugged in, or changed from their own buttons.
            _brightness.Refresh();
        }
        else
        {
            Page = ControlCenterPage.Main;
        }
    }

    partial void OnPageChanged(ControlCenterPage oldValue, ControlCenterPage newValue)
    {
        OnPropertyChanged(nameof(IsMainPage));
        if (oldValue == ControlCenterPage.Network)
        {
            Network.SetActive(false);
        }

        switch (newValue)
        {
            case ControlCenterPage.Network:
                Network.SetActive(true);
                break;
            case ControlCenterPage.Sound:
                Sound.SwitchError = null;
                break;
        }
    }

    [RelayCommand]
    private void ShowPage(ControlCenterPage page) => Page = page;

    [RelayCommand]
    private void Back() => Page = ControlCenterPage.Main;

    /// <summary>
    /// "Do not disturb" can only be read (see <see cref="IDoNotDisturbService"/>): its switch is at
    /// the top of Settings › Notifications.
    /// </summary>
    [RelayCommand]
    private void OpenFocus() => _settings.Open(SettingsLauncher.Notifications);

    [RelayCommand]
    private void OpenDisplaySettings() => _settings.Open(SettingsLauncher.Display);

    [RelayCommand]
    private Task PlayPause() => _mediaService.PlayPauseAsync();

    [RelayCommand]
    private Task Previous() => _mediaService.PreviousAsync();

    [RelayCommand]
    private Task Next() => _mediaService.NextAsync();

    private void ApplyBrightness()
    {
        var displays = _brightness.Displays;
        if (!Displays.Select(d => (d.Id, d.Name)).SequenceEqual(displays.Select(d => (d.Id, d.Name))))
        {
            // Displays plugged in or out: new sliders.
            Displays.Clear();
            foreach (var display in displays)
            {
                Displays.Add(new DisplayBrightnessItem(display.Id, display.Name, Math.Round(display.Percent), _brightness.Set));
            }
        }
        else
        {
            for (var i = 0; i < displays.Count; i++)
            {
                if (Math.Abs(Displays[i].Percent - displays[i].Percent) >= 0.5)
                {
                    Displays[i].Show(displays[i].Percent);
                }
            }
        }

        HasBrightness = Displays.Count > 0;
        ShowDisplayNames = Displays.Count > 1;
    }

    private void ApplyMedia(MediaState state)
    {
        if (!ReferenceEquals(state.Thumbnail, Media.Thumbnail) || MediaArt is null)
        {
            MediaArt = Decode(state.Thumbnail);
        }

        Media = state;
    }

    private ImageSource? Decode(byte[]? bytes)
    {
        if (bytes is null)
        {
            return null;
        }

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 96;
            image.StreamSource = new MemoryStream(bytes);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or InvalidOperationException or ArgumentException)
        {
            _logger.LogDebug(ex, "Media: unreadable cover");
            return null;
        }
    }
}
