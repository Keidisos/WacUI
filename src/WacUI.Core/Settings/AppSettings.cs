namespace WacUI.Core.Settings;

/// <summary>Root of %LOCALAPPDATA%\WacUI\settings.json.</summary>
public sealed class AppSettings
{
    public ClockSettings Clock { get; set; } = new();
}

public sealed class ClockSettings
{
    /// <summary>24-hour clock (15:01) instead of 12-hour (3:01 PM).</summary>
    public bool Use24Hour { get; set; } = true;

    public bool ShowSeconds { get; set; }

    /// <summary>Abbreviated day name, e.g. "mar.".</summary>
    public bool ShowWeekday { get; set; } = true;

    /// <summary>Day and abbreviated month, e.g. "15 déc.".</summary>
    public bool ShowDate { get; set; } = true;

    /// <summary>
    /// .NET date/time format string that overrides every other option when set,
    /// e.g. "dddd d MMMM HH:mm".
    /// </summary>
    public string? CustomFormat { get; set; }
}
