using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WacUI.Core.Network;
using WacUI.Services;

namespace WacUI.ViewModels;

/// <summary>A paired device in the Bluetooth panel.</summary>
public sealed class BluetoothDeviceItem(BluetoothDeviceInfo device)
{
    public string Name => device.Name;

    public bool IsConnected => device.IsConnected;

    public string Status => device.IsConnected ? "Connecté" : "Non connecté";

    /// <summary>Segoe Fluent Icons glyph for the kind of device.</summary>
    public string Glyph => device.Kind switch
    {
        BluetoothDeviceKind.Audio => "",
        BluetoothDeviceKind.Keyboard => "",
        BluetoothDeviceKind.Mouse => "",
        BluetoothDeviceKind.Phone => "",
        BluetoothDeviceKind.Computer => "",
        _ => "",
    };
}

/// <summary>Bluetooth item (hidden without an adapter): on/off switch, paired devices and Settings link.</summary>
public sealed partial class BluetoothViewModel : ObservableObject, IDisposable
{
    private readonly IBluetoothService _bluetooth;
    private readonly SettingsLauncher _settings;
    private readonly Action _unsubscribe;
    private bool _applying;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private bool _hasAdapter;

    [ObservableProperty]
    private bool _isEnabled;

    [ObservableProperty]
    private bool _hasDevices;

    public BluetoothViewModel(IBluetoothService bluetooth, SettingsLauncher settings)
    {
        _bluetooth = bluetooth;
        _settings = settings;
        EventHandler onChanged = (_, _) => Application.Current?.Dispatcher.BeginInvoke(Apply);
        EventHandler onDevices = (_, _) => Application.Current?.Dispatcher.BeginInvoke(ApplyDevices);
        bluetooth.Changed += onChanged;
        bluetooth.DevicesChanged += onDevices;
        _unsubscribe = () =>
        {
            bluetooth.Changed -= onChanged;
            bluetooth.DevicesChanged -= onDevices;
        };
    }

    public void Dispose() => _unsubscribe();

    /// <summary>The paired devices, connected first (shown while the radio is on).</summary>
    public ObservableCollection<BluetoothDeviceItem> Devices { get; } = [];

    public string StatusText
    {
        get
        {
            if (!IsEnabled)
            {
                return "Désactivé";
            }

            var connected = Devices.Count(d => d.IsConnected);
            return connected switch
            {
                0 => "Activé",
                1 => Devices.First(d => d.IsConnected).Name,
                _ => $"{connected} appareils connectés",
            };
        }
    }

    public string Tooltip => IsEnabled ? $"Bluetooth : {StatusText}" : "Bluetooth : désactivé";

    /// <summary>Starts the radio service (call once on the UI thread).</summary>
    public async Task InitializeAsync()
    {
        await _bluetooth.InitializeAsync();
        Apply();
        ApplyDevices();
    }

    partial void OnIsEnabledChanged(bool value)
    {
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(Tooltip));
        if (!_applying)
        {
            _ = _bluetooth.SetEnabledAsync(value);
        }
    }

    [RelayCommand]
    private void OpenSettings()
    {
        IsOpen = false;
        _settings.Open(SettingsLauncher.Bluetooth);
    }

    private void Apply()
    {
        _applying = true;
        try
        {
            HasAdapter = _bluetooth.HasAdapter;
            IsEnabled = _bluetooth.IsEnabled;
            if (!HasAdapter)
            {
                IsOpen = false;
            }
        }
        finally
        {
            _applying = false;
        }
    }

    private void ApplyDevices()
    {
        Devices.Clear();
        foreach (var device in _bluetooth.Devices)
        {
            Devices.Add(new BluetoothDeviceItem(device));
        }

        HasDevices = Devices.Count > 0;
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(Tooltip));
    }
}
