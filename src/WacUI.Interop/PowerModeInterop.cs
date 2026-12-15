using System.Runtime.InteropServices;

namespace WacUI.Interop;

/// <summary>Effective power mode reported by Windows (documented, Windows 10 1809+).</summary>
public enum EffectivePowerMode
{
    BatterySaver = 0,
    BetterBattery = 1,
    Balanced = 2,
    HighPerformance = 3,
    MaxPerformance = 4,
    GameMode = 5,
    MixedReality = 6,
}

/// <summary>
/// Windows 11 "Power mode" (Settings &gt; System &gt; Power).
/// Reading/notifications use the documented PowerRegisterForEffectivePowerModeNotifications.
/// Changing the mode uses PowerGetEffectiveOverlayScheme / PowerSetActiveOverlayScheme:
/// <b>undocumented</b> powrprof.dll exports (the ones the Settings app uses), approved by the
/// user. Every call is guarded so a future Windows change only disables the selector.
/// </summary>
public static class PowerModeInterop
{
    private const uint EffectivePowerModeV2 = 2;

    // Overlay schemes behind the three Settings choices.
    public static readonly Guid BestPowerEfficiency = new("961cc777-2547-4f9d-8174-7d86181b8a7a");
    public static readonly Guid Balanced = Guid.Empty;
    public static readonly Guid BestPerformance = new("ded574b5-45a0-4f42-8737-46345c09c238");

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate void EffectivePowerModeCallback(EffectivePowerMode mode, nint context);

    [DllImport("powrprof.dll")]
    private static extern int PowerRegisterForEffectivePowerModeNotifications(
        uint version, EffectivePowerModeCallback callback, nint context, out nint registrationHandle);

    [DllImport("powrprof.dll")]
    private static extern int PowerUnregisterFromEffectivePowerModeNotifications(nint registrationHandle);

    private static readonly Guid BalancedPlan = new("381b4222-f694-41f0-9685-ff5bb260df2e");

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(nint userRootPowerKey, out nint activePolicyGuid);

    [DllImport("kernel32.dll")]
    private static extern nint LocalFree(nint mem);

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetEffectiveOverlayScheme(out Guid overlaySchemeGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveOverlayScheme(Guid overlaySchemeGuid);

    /// <summary>
    /// Subscribes to effective power mode changes; the callback also fires once right away
    /// with the current mode. Dispose the result to unsubscribe.
    /// </summary>
    public static IDisposable? Subscribe(Action<EffectivePowerMode> onChanged)
    {
        var subscription = new Subscription(onChanged);
        return subscription.Register() ? subscription : null;
    }

    /// <summary>
    /// True when the active power plan is Balanced (documented PowerGetActiveScheme). Windows only
    /// honours the power mode overlay on that plan; Settings greys the selector out otherwise.
    /// </summary>
    public static bool IsBalancedPlanActive()
    {
        if (PowerGetActiveScheme(0, out var ptr) != 0 || ptr == 0)
        {
            return false;
        }

        try
        {
            return Marshal.PtrToStructure<Guid>(ptr) == BalancedPlan;
        }
        finally
        {
            LocalFree(ptr);
        }
    }

    /// <summary>Current overlay scheme, or null if the (undocumented) API is unavailable.</summary>
    public static Guid? TryGetOverlay()
    {
        try
        {
            return PowerGetEffectiveOverlayScheme(out var guid) == 0 ? guid : null;
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            return null;
        }
    }

    public static bool TrySetOverlay(Guid overlay)
    {
        try
        {
            return PowerSetActiveOverlayScheme(overlay) == 0;
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            return false;
        }
    }

    private sealed class Subscription(Action<EffectivePowerMode> onChanged) : IDisposable
    {
        private readonly EffectivePowerModeCallback _callback = (mode, _) => onChanged(mode); // kept alive
        private nint _handle;

        public bool Register()
        {
            try
            {
                return PowerRegisterForEffectivePowerModeNotifications(EffectivePowerModeV2, _callback, 0, out _handle) == 0;
            }
            catch (EntryPointNotFoundException)
            {
                return false;
            }
        }

        public void Dispose()
        {
            if (_handle != 0)
            {
                PowerUnregisterFromEffectivePowerModeNotifications(_handle);
                _handle = 0;
            }
        }
    }
}
