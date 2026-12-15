using WacUI.Core.Power;
using WacUI.Interop;

namespace WacUI.Core.Tests.Power;

public sealed class PowerModelsTests
{
    [Theory]
    [InlineData(45, "45 min restantes")]
    [InlineData(60, "1 h restantes")]
    [InlineData(192, "3 h 12 min restantes")]
    [InlineData(65, "1 h 05 min restantes")]
    public void FormatRemaining(int minutes, string expected) =>
        Assert.Equal(expected, BatteryState.FormatRemaining(TimeSpan.FromMinutes(minutes)));

    [Fact]
    public void Status_Charging() =>
        Assert.Equal("En charge", new BatteryState(true, 40, true, true, null).StatusText);

    [Fact]
    public void Status_FullOnAc() =>
        Assert.Equal("Chargée", new BatteryState(true, 100, false, true, null).StatusText);

    [Fact]
    public void Status_PluggedNotCharging() =>
        Assert.Equal("Branchée, pas en charge", new BatteryState(true, 80, false, true, null).StatusText);

    [Fact]
    public void Status_OnBatteryWithEstimate() =>
        Assert.Equal("2 h 30 min restantes", new BatteryState(true, 60, false, false, TimeSpan.FromMinutes(150)).StatusText);

    [Fact]
    public void Status_OnBatteryWithoutEstimate() =>
        Assert.Equal("Calcul du temps restant…", new BatteryState(true, 60, false, false, null).StatusText);

    [Theory]
    [InlineData(20, false, true)]
    [InlineData(21, false, false)]
    [InlineData(10, true, false)]
    public void IsLow_OnlyOnBattery(int percent, bool onAc, bool expected) =>
        Assert.Equal(expected, new BatteryState(true, percent, false, onAc, null).IsLow);

    [Theory]
    [InlineData(PowerMode.Efficiency)]
    [InlineData(PowerMode.Balanced)]
    [InlineData(PowerMode.Performance)]
    public void Overlay_RoundTrips(PowerMode mode) =>
        Assert.Equal(mode, PowerModes.FromOverlay(PowerModes.ToOverlay(mode)));

    [Fact]
    public void Overlay_UnknownGuidIsNull() =>
        Assert.Null(PowerModes.FromOverlay(Guid.NewGuid()));

    [Theory]
    [InlineData(EffectivePowerMode.BatterySaver, PowerMode.Efficiency)]
    [InlineData(EffectivePowerMode.BetterBattery, PowerMode.Efficiency)]
    [InlineData(EffectivePowerMode.Balanced, PowerMode.Balanced)]
    [InlineData(EffectivePowerMode.MixedReality, PowerMode.Balanced)]
    [InlineData(EffectivePowerMode.HighPerformance, PowerMode.Performance)]
    [InlineData(EffectivePowerMode.MaxPerformance, PowerMode.Performance)]
    [InlineData(EffectivePowerMode.GameMode, PowerMode.Performance)]
    public void FromEffective(EffectivePowerMode effective, PowerMode expected) =>
        Assert.Equal(expected, PowerModes.FromEffective(effective));

    [Fact]
    public void Labels_AreFrench()
    {
        Assert.Equal("Économie d'énergie", PowerModes.Label(PowerMode.Efficiency));
        Assert.Equal("Équilibré", PowerModes.Label(PowerMode.Balanced));
        Assert.Equal("Performances", PowerModes.Label(PowerMode.Performance));
    }
}
