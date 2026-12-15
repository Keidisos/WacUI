using System.Globalization;
using WacUI.Core.Settings;

namespace WacUI.Core.Clock;

/// <summary>Formats the menu-bar clock text, e.g. "mar. 15 déc. 15:01".</summary>
public static class ClockFormatter
{
    public static string Format(DateTime time, ClockSettings settings, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(culture);

        if (!string.IsNullOrWhiteSpace(settings.CustomFormat))
        {
            try
            {
                return time.ToString(settings.CustomFormat, culture);
            }
            catch (FormatException)
            {
                // Fall through to the structured options.
            }
        }

        var parts = new List<string>(3);
        if (settings.ShowWeekday)
        {
            parts.Add(time.ToString("ddd", culture));
        }
        if (settings.ShowDate)
        {
            parts.Add(time.ToString("d MMM", culture));
        }
        parts.Add(FormatTime(time, settings, culture));

        return string.Join(" ", parts);
    }

    private static string FormatTime(DateTime time, ClockSettings settings, CultureInfo culture)
    {
        if (settings.Use24Hour)
        {
            return time.ToString(settings.ShowSeconds ? "HH:mm:ss" : "HH:mm", culture);
        }

        var clock = time.ToString(settings.ShowSeconds ? "h:mm:ss" : "h:mm", culture);
        var designator = time.Hour < 12
            ? culture.DateTimeFormat.AMDesignator
            : culture.DateTimeFormat.PMDesignator;

        // Some cultures (fr-FR) have no AM/PM designators: use the invariant ones.
        if (string.IsNullOrEmpty(designator))
        {
            designator = time.Hour < 12 ? "AM" : "PM";
        }

        return $"{clock} {designator}";
    }
}
