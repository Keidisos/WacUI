using System.Globalization;
using WacUI.Core.Clock;
using WacUI.Core.Settings;

namespace WacUI.Core.Tests.Clock;

public sealed class ClockFormatterTests
{
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    private static readonly DateTime Afternoon = new(2026, 12, 15, 15, 1, 9);
    private static readonly DateTime Morning = new(2026, 12, 15, 9, 5, 0);

    [Fact]
    public void Defaults_ShowWeekdayDateAnd24HourTime()
    {
        Assert.Equal("mar. 15 déc. 15:01", ClockFormatter.Format(Afternoon, new ClockSettings(), French));
    }

    [Fact]
    public void Seconds_AreAppendedWhenEnabled()
    {
        var settings = new ClockSettings { ShowSeconds = true };

        Assert.Equal("mar. 15 déc. 15:01:09", ClockFormatter.Format(Afternoon, settings, French));
    }

    [Fact]
    public void TimeOnly_WhenWeekdayAndDateAreHidden()
    {
        var settings = new ClockSettings { ShowWeekday = false, ShowDate = false };

        Assert.Equal("09:05", ClockFormatter.Format(Morning, settings, French));
    }

    [Fact]
    public void TwelveHour_UsesCultureDesignators()
    {
        var settings = new ClockSettings { Use24Hour = false, ShowWeekday = false, ShowDate = false };

        Assert.Equal("3:01 PM", ClockFormatter.Format(Afternoon, settings, English));
        Assert.Equal("9:05 AM", ClockFormatter.Format(Morning, settings, English));
    }

    [Fact]
    public void TwelveHour_FallsBackToAmPm_WhenCultureHasNoDesignator()
    {
        var settings = new ClockSettings { Use24Hour = false, ShowWeekday = false, ShowDate = false };

        Assert.Equal("3:01 PM", ClockFormatter.Format(Afternoon, settings, French));
    }

    [Fact]
    public void CustomFormat_OverridesOptions()
    {
        var settings = new ClockSettings { CustomFormat = "dddd d MMMM HH:mm" };

        Assert.Equal("mardi 15 décembre 15:01", ClockFormatter.Format(Afternoon, settings, French));
    }

    [Fact]
    public void InvalidCustomFormat_FallsBackToOptions()
    {
        var settings = new ClockSettings { CustomFormat = "%", ShowWeekday = false, ShowDate = false };

        Assert.Equal("15:01", ClockFormatter.Format(Afternoon, settings, French));
    }
}
