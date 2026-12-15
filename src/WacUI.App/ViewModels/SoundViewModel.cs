using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WacUI.Core.Audio;
using WacUI.Services;

namespace WacUI.ViewModels;

public sealed partial class AudioDeviceItem(string id, string name, bool isDefault) : ObservableObject
{
    public string Id { get; } = id;

    public string Name { get; } = name;

    public bool IsDefault { get; } = isDefault;
}

/// <summary>Sound item: icon in the bar, volume slider, mute and output choice in its panel.</summary>
public sealed partial class SoundViewModel : ObservableObject, IDisposable
{
    /// <summary>Volume change for one mouse-wheel notch on the icon (Windows uses 2 %).</summary>
    private const double WheelStep = 2;

    private readonly IAudioService _audio;
    private readonly SettingsLauncher _settings;
    private readonly Action _unsubscribe;
    private bool _applying;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private bool _hasDevice;

    [ObservableProperty]
    private double _volume;

    [ObservableProperty]
    private bool _isMuted;

    [ObservableProperty]
    private string _iconGlyph = StatusGlyphs.Muted;

    [ObservableProperty]
    private string _tooltip = string.Empty;

    [ObservableProperty]
    private string? _switchError;

    public SoundViewModel(IAudioService audio, SettingsLauncher settings)
    {
        _audio = audio;
        _settings = settings;
        Apply(audio.Current);
        EventHandler<AudioState> onChanged = (_, state) => Application.Current?.Dispatcher.BeginInvoke(() => Apply(state));
        audio.Changed += onChanged;
        _unsubscribe = () => audio.Changed -= onChanged;
    }

    /// <summary>Stops following the audio service (the bar of a removed monitor).</summary>
    public void Dispose() => _unsubscribe();

    public ObservableCollection<AudioDeviceItem> Devices { get; } = [];

    public string VolumeText => $"{Math.Round(Volume)} %";

    public void OnWheel(int delta)
    {
        if (!HasDevice)
        {
            return;
        }

        var notches = delta / 120.0;
        Volume = Math.Clamp(Math.Round(Volume + (notches * WheelStep)), 0, 100);
    }

    partial void OnIsOpenChanged(bool value)
    {
        if (value)
        {
            SwitchError = null;
        }
    }

    partial void OnVolumeChanged(double value)
    {
        OnPropertyChanged(nameof(VolumeText));
        if (!_applying)
        {
            _audio.SetVolume((float)(value / 100));
        }
    }

    partial void OnIsMutedChanged(bool value)
    {
        if (!_applying)
        {
            _audio.SetMuted(value);
        }
    }

    [RelayCommand]
    private void ToggleMute() => IsMuted = !IsMuted;

    [RelayCommand]
    private void SelectDevice(AudioDeviceItem device)
    {
        if (device.IsDefault)
        {
            return;
        }

        SwitchError = _audio.SetDefaultDevice(device.Id)
            ? null
            : "Windows a refusé de changer la sortie. Utilisez les réglages du son.";
    }

    [RelayCommand]
    private void OpenSettings()
    {
        IsOpen = false;
        _settings.Open(SettingsLauncher.Sound);
    }

    private void Apply(AudioState state)
    {
        _applying = true;
        try
        {
            HasDevice = state.HasDevice;
            // While dragging, the slider already shows the value; only sync real external changes.
            if (Math.Abs(Volume - (state.Volume * 100)) >= 0.5)
            {
                Volume = state.VolumePercent;
            }

            IsMuted = state.IsMuted;
            IconGlyph = StatusGlyphs.ForVolume(state.IconLevel, state.IsMuted || !state.HasDevice);
            Tooltip = !state.HasDevice ? "Aucune sortie audio"
                : state.IsMuted ? "Son coupé"
                : $"Volume : {state.VolumePercent} %";

            if (!Devices.Select(d => (d.Id, d.Name, d.IsDefault))
                    .SequenceEqual(state.Devices.Select(d => (d.Id, d.Name, d.Id == state.DefaultDeviceId))))
            {
                Devices.Clear();
                foreach (var device in state.Devices)
                {
                    Devices.Add(new AudioDeviceItem(device.Id, device.Name, device.Id == state.DefaultDeviceId));
                }
            }
        }
        finally
        {
            _applying = false;
        }
    }
}
