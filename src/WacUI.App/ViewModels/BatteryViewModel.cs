using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WacUI.Core.Power;
using WacUI.Services;

namespace WacUI.ViewModels;

public sealed partial class PowerModeItem(PowerMode mode) : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public PowerMode Mode { get; } = mode;

    public string Label { get; } = PowerModes.Label(mode);
}

/// <summary>Battery item (hidden without a battery) with the power mode selector in its panel.</summary>
public sealed partial class BatteryViewModel : ObservableObject, IDisposable
{
    /// <summary>Inner width of the drawn battery body, in DIP.</summary>
    private const double FillMaxWidth = 18;

    private readonly IPowerModeService _powerMode;
    private readonly SettingsLauncher _settings;
    private readonly Action _unsubscribe;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private BatteryState _battery = BatteryState.None;

    public BatteryViewModel(IBatteryService battery, IPowerModeService powerMode, SettingsLauncher settings)
    {
        _powerMode = powerMode;
        _settings = settings;
        PowerModes = [new(PowerMode.Efficiency), new(PowerMode.Balanced), new(PowerMode.Performance)];

        Battery = battery.Current;
        UpdatePowerMode(powerMode.Current);
        EventHandler<BatteryState> onBattery = (_, state) => Application.Current?.Dispatcher.BeginInvoke(() => Battery = state);
        EventHandler<PowerMode?> onPowerMode = (_, mode) => Application.Current?.Dispatcher.BeginInvoke(() => UpdatePowerMode(mode));
        battery.Changed += onBattery;
        powerMode.Changed += onPowerMode;
        _unsubscribe = () =>
        {
            battery.Changed -= onBattery;
            powerMode.Changed -= onPowerMode;
        };
    }

    public void Dispose() => _unsubscribe();

    public IReadOnlyList<PowerModeItem> PowerModes { get; }

    public bool IsPowerModeSupported => _powerMode.IsSupported;

    public double FillWidth => Math.Max(1.5, FillMaxWidth * Battery.Percent / 100.0);

    public string Tooltip => $"Batterie : {Battery.PercentText} — {Battery.StatusText}";

    partial void OnBatteryChanged(BatteryState value)
    {
        OnPropertyChanged(nameof(FillWidth));
        OnPropertyChanged(nameof(Tooltip));
    }

    [RelayCommand]
    private void SelectPowerMode(PowerModeItem item)
    {
        if (!item.IsSelected && _powerMode.TrySet(item.Mode))
        {
            UpdatePowerMode(item.Mode);
        }
    }

    [RelayCommand]
    private void OpenSettings()
    {
        IsOpen = false;
        _settings.Open(SettingsLauncher.Power);
    }

    private void UpdatePowerMode(PowerMode? mode)
    {
        foreach (var item in PowerModes)
        {
            item.IsSelected = item.Mode == mode;
        }
    }
}
