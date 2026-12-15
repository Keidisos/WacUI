using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WacUI.Core.Network;
using WacUI.Services;

namespace WacUI.ViewModels;

/// <summary>Bluetooth item (hidden without an adapter): on/off switch and Settings link.</summary>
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

    public BluetoothViewModel(IBluetoothService bluetooth, SettingsLauncher settings)
    {
        _bluetooth = bluetooth;
        _settings = settings;
        EventHandler onChanged = (_, _) => Application.Current?.Dispatcher.BeginInvoke(Apply);
        bluetooth.Changed += onChanged;
        _unsubscribe = () => bluetooth.Changed -= onChanged;
    }

    public void Dispose() => _unsubscribe();

    public string StatusText => IsEnabled ? "Activé" : "Désactivé";

    public string Tooltip => $"Bluetooth : {StatusText.ToLowerInvariant()}";

    /// <summary>Starts the radio service (call once on the UI thread).</summary>
    public async Task InitializeAsync()
    {
        await _bluetooth.InitializeAsync();
        Apply();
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
}
