using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using WacUI.Interop;
using Windows.System.Power;

namespace WacUI.Core.Power;

/// <summary>Battery level and charging state from Windows.System.Power.PowerManager, event-driven.</summary>
public sealed class BatteryService : IBatteryService, IDisposable
{
    private readonly ILogger<BatteryService> _logger;
    private readonly object _gate = new();
    private BatteryState _current;

    public BatteryService(ILogger<BatteryService> logger)
    {
        _logger = logger;
        _current = Read();
        PowerManager.BatteryStatusChanged += OnChanged;
        PowerManager.RemainingChargePercentChanged += OnChanged;
        PowerManager.PowerSupplyStatusChanged += OnChanged;
        PowerManager.RemainingDischargeTimeChanged += OnChanged;
        _logger.LogInformation("Battery: {State}", _current.HasBattery ? $"{_current.Percent} %, {_current.StatusText}" : "none");
    }

    public BatteryState Current
    {
        get { lock (_gate) { return _current; } }
    }

    public event EventHandler<BatteryState>? Changed;

    public void Dispose()
    {
        PowerManager.BatteryStatusChanged -= OnChanged;
        PowerManager.RemainingChargePercentChanged -= OnChanged;
        PowerManager.PowerSupplyStatusChanged -= OnChanged;
        PowerManager.RemainingDischargeTimeChanged -= OnChanged;
    }

    private void OnChanged(object? sender, object e)
    {
        var state = Read();
        lock (_gate)
        {
            if (state == _current)
            {
                return;
            }

            _current = state;
        }

        Changed?.Invoke(this, state);
    }

    private BatteryState Read()
    {
        try
        {
            var status = PowerManager.BatteryStatus;
            if (status == BatteryStatus.NotPresent)
            {
                return BatteryState.None;
            }

            var onAc = PowerManager.PowerSupplyStatus != PowerSupplyStatus.NotPresent;
            var remaining = PowerManager.RemainingDischargeTime;
            return new BatteryState(
                HasBattery: true,
                Percent: Math.Clamp(PowerManager.RemainingChargePercent, 0, 100),
                IsCharging: status == BatteryStatus.Charging,
                IsOnAcPower: onAc,
                TimeRemaining: !onAc && remaining > TimeSpan.Zero && remaining < TimeSpan.FromDays(2) ? remaining : null);
        }
        catch (COMException ex)
        {
            _logger.LogWarning(ex, "Could not read the battery state");
            return BatteryState.None;
        }
    }
}

/// <summary>
/// Windows 11 power mode (Efficiency / Balanced / Performance). Reading and setting use the
/// undocumented overlay API approved by the user; if it is missing, or the active power plan
/// is not Balanced (Windows then ignores the overlay), the selector is hidden.
/// </summary>
public sealed class PowerModeService : IPowerModeService, IDisposable
{
    private readonly ILogger<PowerModeService> _logger;
    private readonly object _gate = new();
    private readonly IDisposable? _subscription;
    private PowerMode? _current;

    public PowerModeService(ILogger<PowerModeService> logger)
    {
        _logger = logger;
        var overlay = PowerModeInterop.TryGetOverlay();
        IsSupported = overlay is not null && PowerModeInterop.IsBalancedPlanActive();
        _current = overlay is { } o ? PowerModes.FromOverlay(o) : null;

        // Documented notifications tell us *when* the mode changes (also from Settings).
        _subscription = PowerModeInterop.Subscribe(OnEffectiveModeChanged);
        _logger.LogInformation(
            "Power mode: {Mode} (selector {Supported}, notifications {Notifications})",
            _current?.ToString() ?? "unknown", IsSupported ? "available" : "hidden", _subscription is null ? "off" : "on");
    }

    public bool IsSupported { get; }

    public PowerMode? Current
    {
        get { lock (_gate) { return _current; } }
    }

    public event EventHandler<PowerMode?>? Changed;

    public bool TrySet(PowerMode mode)
    {
        if (!IsSupported)
        {
            return false;
        }

        var ok = PowerModeInterop.TrySetOverlay(PowerModes.ToOverlay(mode));
        _logger.Log(ok ? LogLevel.Information : LogLevel.Warning, "Set power mode {Mode}: {Result}", mode, ok ? "ok" : "refused");
        if (ok)
        {
            Update(mode);
        }

        return ok;
    }

    public void Dispose() => _subscription?.Dispose();

    private void OnEffectiveModeChanged(EffectivePowerMode effective)
    {
        // The overlay is what the user picked; the effective mode can also be game mode, etc.
        var mode = PowerModeInterop.TryGetOverlay() is { } overlay
            ? PowerModes.FromOverlay(overlay) ?? PowerModes.FromEffective(effective)
            : PowerModes.FromEffective(effective);
        Update(mode);
    }

    private void Update(PowerMode mode)
    {
        lock (_gate)
        {
            if (_current == mode)
            {
                return;
            }

            _current = mode;
        }

        _logger.LogInformation("Power mode: {Mode}", mode);
        Changed?.Invoke(this, mode);
    }
}
