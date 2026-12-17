namespace WacUI.Core.Settings;

/// <summary>Root of %LOCALAPPDATA%\WacUI\settings.json.</summary>
public sealed class AppSettings
{
    public ClockSettings Clock { get; set; } = new();

    public TopBarSettings TopBar { get; set; } = new();

    public DockSettings Dock { get; set; } = new();

    public TaskbarSettings Taskbar { get; set; } = new();

    public AppearanceSettings Appearance { get; set; } = new();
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

public sealed class TopBarSettings
{
    /// <summary>
    /// Overlap mode: the bar hides when a window overlaps it and comes back while the pointer
    /// touches the top edge of the screen. When false, its space is reserved (maximised
    /// windows stop below it).
    /// </summary>
    public bool AutoHide { get; set; } = true;

    /// <summary>
    /// A menu bar on every monitor (default). When false, only on the primary monitor.
    /// </summary>
    public bool AllMonitors { get; set; } = true;

    /// <summary>
    /// Shows the icons of the notification area (apps running in the background) behind a
    /// chevron. WacUI then receives them before Explorer, which still gets them all.
    /// </summary>
    public bool NotificationArea { get; set; } = true;
}

public sealed class DockSettings
{
    /// <summary>Icon size at rest, in DIP (24..96).</summary>
    public int IconSize { get; set; } = 40;

    /// <summary>Grow icons under the pointer.</summary>
    public bool Magnification { get; set; } = true;

    /// <summary>Size of the icon under the pointer when magnification is on, in DIP.</summary>
    public int MagnifiedSize { get; set; } = 64;

    /// <summary>
    /// Overlap mode: the Dock hides when a window overlaps it and comes back while the pointer
    /// touches the bottom edge of the screen. When false, its space is reserved.
    /// </summary>
    public bool AutoHide { get; set; } = true;

    /// <summary>A Dock on every monitor (default). When false, only on the primary monitor.</summary>
    public bool AllMonitors { get; set; } = true;

    /// <summary>Show live previews of an app's windows while the pointer rests on its icon.</summary>
    public bool WindowPreviews { get; set; } = true;

    /// <summary>Badges on app icons: notification count, taskbar progress and overlay icons.</summary>
    public bool Badges { get; set; } = true;
}

public sealed class TaskbarSettings
{
    /// <summary>
    /// Hide the Windows taskbar while WacUI runs (it always comes back when WacUI exits).
    /// </summary>
    public bool HideWindowsTaskbar { get; set; } = true;
}

/// <summary>The glass of the bars, the Dock, the menus and the Launchpad.</summary>
public sealed class AppearanceSettings
{
    /// <summary>
    /// Strength of the blur, in percent: 100 is the full Windows material, lower values let the
    /// desktop show through sharper (the material is faded), 0 leaves no blur.
    /// </summary>
    public int BlurIntensity { get; set; } = 100;

    /// <summary>
    /// Opacity of the tint drawn over the blur, in percent: 0 is the lightest glass (default),
    /// 100 a near-opaque fill in the colours of the theme.
    /// </summary>
    public int TintOpacity { get; set; }

    /// <summary>A percentage brought back between 0 and 100 (hand-edited settings file).</summary>
    public static int Clamp(int percent) => Math.Clamp(percent, 0, 100);
}
