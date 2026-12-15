using WacUI.Interop;

namespace WacUI.Core.Power;

/// <param name="TimeRemaining">Estimated time on battery, null when unknown or plugged in.</param>
public sealed record BatteryState(bool HasBattery, int Percent, bool IsCharging, bool IsOnAcPower, TimeSpan? TimeRemaining)
{
    public static BatteryState None { get; } = new(false, 0, false, true, null);

    public string PercentText => $"{Percent} %";

    public string SourceText => IsOnAcPower ? "Secteur" : "Batterie";

    public string StatusText => IsCharging ? "En charge"
        : IsOnAcPower ? (Percent >= 99 ? "Chargée" : "Branchée, pas en charge")
        : TimeRemaining is { } t ? FormatRemaining(t)
        : "Calcul du temps restant…";

    public bool IsLow => !IsOnAcPower && Percent <= 20;

    /// <summary>"3 h 12 min restantes", "45 min restantes".</summary>
    public static string FormatRemaining(TimeSpan time)
    {
        var minutes = (int)Math.Round(time.TotalMinutes);
        var h = minutes / 60;
        var m = minutes % 60;
        var text = h > 0 ? (m > 0 ? $"{h} h {m:00} min" : $"{h} h") : $"{m} min";
        return $"{text} restantes";
    }
}

public interface IBatteryService
{
    BatteryState Current { get; }

    event EventHandler<BatteryState>? Changed;
}

public enum PowerMode
{
    Efficiency,
    Balanced,
    Performance,
}

public interface IPowerModeService
{
    /// <summary>False when the selector cannot work (API missing, non-Balanced power plan...).</summary>
    bool IsSupported { get; }

    PowerMode? Current { get; }

    event EventHandler<PowerMode?>? Changed;

    bool TrySet(PowerMode mode);
}

public static class PowerModes
{
    public static string Label(PowerMode mode) => mode switch
    {
        PowerMode.Efficiency => "Économie d'énergie",
        PowerMode.Balanced => "Équilibré",
        PowerMode.Performance => "Performances",
        _ => mode.ToString(),
    };

    public static Guid ToOverlay(PowerMode mode) => mode switch
    {
        PowerMode.Efficiency => PowerModeInterop.BestPowerEfficiency,
        PowerMode.Performance => PowerModeInterop.BestPerformance,
        _ => PowerModeInterop.Balanced,
    };

    public static PowerMode? FromOverlay(Guid overlay) =>
        overlay == PowerModeInterop.BestPowerEfficiency ? PowerMode.Efficiency
        : overlay == PowerModeInterop.BestPerformance ? PowerMode.Performance
        : overlay == PowerModeInterop.Balanced ? PowerMode.Balanced
        : null;

    /// <summary>Maps what Windows reports (it also knows battery saver, game mode...).</summary>
    public static PowerMode FromEffective(EffectivePowerMode mode) => mode switch
    {
        EffectivePowerMode.BatterySaver or EffectivePowerMode.BetterBattery => PowerMode.Efficiency,
        EffectivePowerMode.HighPerformance or EffectivePowerMode.MaxPerformance or EffectivePowerMode.GameMode => PowerMode.Performance,
        _ => PowerMode.Balanced,
    };
}
