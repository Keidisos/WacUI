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
    PowerMode,
}

/// <summary>
/// The control centre, as on macOS: Wi-Fi, Bluetooth, focus, power mode, display brightness,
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
    private bool _applying;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private ControlCenterPage _page;

    [ObservableProperty]
    private bool _hasBrightness;

    [ObservableProperty]
    private double _brightnessPercent;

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
        BatteryViewModel battery,
        IBrightnessService brightness,
        IMediaService media,
        IDoNotDisturbService doNotDisturb,
        SettingsLauncher settings,
        ILogger<ControlCenterViewModel> logger)
    {
        Network = network;
        Bluetooth = bluetooth;
        Sound = sound;
        Battery = battery;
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
        PropertyChangedEventHandler onPowerMode = (_, e) =>
        {
            if (e.PropertyName == nameof(PowerModeItem.IsSelected))
            {
                OnPropertyChanged(nameof(PowerModeText));
            }
        };
        EventHandler onBrightness = (_, _) => Application.Current?.Dispatcher.BeginInvoke(ApplyBrightness);
        EventHandler<MediaState> onMedia = (_, state) => Application.Current?.Dispatcher.BeginInvoke(() => ApplyMedia(state));
        EventHandler onDoNotDisturb = (_, _) => Application.Current?.Dispatcher.BeginInvoke(() => IsDoNotDisturbOn = _doNotDisturb.IsOn);

        network.PropertyChanged += onNetwork;
        foreach (var mode in battery.PowerModes)
        {
            mode.PropertyChanged += onPowerMode;
        }

        brightness.Changed += onBrightness;
        media.Changed += onMedia;
        doNotDisturb.Changed += onDoNotDisturb;
        _unsubscribe = () =>
        {
            network.PropertyChanged -= onNetwork;
            foreach (var mode in battery.PowerModes)
            {
                mode.PropertyChanged -= onPowerMode;
            }

            brightness.Changed -= onBrightness;
            media.Changed -= onMedia;
            doNotDisturb.Changed -= onDoNotDisturb;
        };
    }

    public NetworkViewModel Network { get; }

    public BluetoothViewModel Bluetooth { get; }

    public SoundViewModel Sound { get; }

    public BatteryViewModel Battery { get; }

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

            return state.Kind switch
            {
                ConnectionKind.None => "Non connecté",
                ConnectionKind.Ethernet => Network.EthernetStatus,
                _ => string.IsNullOrEmpty(state.Name) ? "Connecté" : state.Name,
            };
        }
    }

    public bool IsConnected => Network.State.Kind != ConnectionKind.None;

    public string PowerModeText => Battery.IsPowerModeSupported
        ? Battery.PowerModes.FirstOrDefault(m => m.IsSelected)?.Label ?? "Inconnu"
        : "Options";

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

    partial void OnBrightnessPercentChanged(double value)
    {
        if (!_applying)
        {
            _brightness.Set(value);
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
    private void OpenPowerMode()
    {
        if (Battery.IsPowerModeSupported)
        {
            Page = ControlCenterPage.PowerMode;
        }
        else
        {
            _settings.Open(SettingsLauncher.Power);
        }
    }

    [RelayCommand]
    private void OpenPowerSettings() => _settings.Open(SettingsLauncher.Power);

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
        _applying = true;
        try
        {
            HasBrightness = _brightness.IsSupported;
            if (Math.Abs(BrightnessPercent - _brightness.Percent) >= 0.5)
            {
                BrightnessPercent = Math.Round(_brightness.Percent);
            }
        }
        finally
        {
            _applying = false;
        }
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
