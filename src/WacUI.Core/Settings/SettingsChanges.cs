using System.Reflection;
using System.Text.Json;

namespace WacUI.Core.Settings;

/// <summary>What changed between two versions of the settings, i.e. what must be applied again.</summary>
[Flags]
public enum SettingsChange
{
    None = 0,

    /// <summary>Clock format: the top bars only need to redraw their clock.</summary>
    Clock = 1 << 0,

    /// <summary>Top bar overlap mode or monitors: the top bars are rebuilt.</summary>
    TopBars = 1 << 1,

    /// <summary>Notification area turned on or off.</summary>
    NotificationArea = 1 << 2,

    /// <summary>Dock sizes, overlap mode or monitors: the Docks are rebuilt.</summary>
    Docks = 1 << 3,

    /// <summary>Hiding of the Windows taskbar.</summary>
    Taskbar = 1 << 4,

    /// <summary>Dock options read live (window previews, badges): nothing to rebuild.</summary>
    DockLive = 1 << 5,

    /// <summary>Blur and tint of the glass: the brushes and backdrops are updated in place.</summary>
    Appearance = 1 << 6,
}

public static class SettingsChanges
{
    private static readonly JsonSerializerOptions JsonOptions = new();

    /// <summary>A deep copy (the settings are plain JSON data).</summary>
    public static AppSettings Clone(AppSettings settings) =>
        JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings, JsonOptions), JsonOptions)!;

    public static SettingsChange Compare(AppSettings before, AppSettings after)
    {
        var change = SettingsChange.None;
        if (!Same(before.Clock, after.Clock))
        {
            change |= SettingsChange.Clock;
        }

        if (before.TopBar.AutoHide != after.TopBar.AutoHide || before.TopBar.AllMonitors != after.TopBar.AllMonitors)
        {
            change |= SettingsChange.TopBars;
        }

        if (before.TopBar.NotificationArea != after.TopBar.NotificationArea)
        {
            change |= SettingsChange.NotificationArea;
        }

        if (before.Dock.WindowPreviews != after.Dock.WindowPreviews || before.Dock.Badges != after.Dock.Badges)
        {
            change |= SettingsChange.DockLive;
        }

        if (!Same(WithoutLiveValues(before.Dock), WithoutLiveValues(after.Dock)))
        {
            change |= SettingsChange.Docks;
        }

        if (!Same(before.Taskbar, after.Taskbar))
        {
            change |= SettingsChange.Taskbar;
        }

        if (!Same(before.Appearance, after.Appearance))
        {
            change |= SettingsChange.Appearance;
        }

        return change;
    }

    /// <summary>
    /// Copies every value of <paramref name="source"/> into <paramref name="target"/>, section by
    /// section, keeping the section objects: the services that hold one see the new values.
    /// </summary>
    public static void CopyInto(AppSettings source, AppSettings target)
    {
        CopyValues(source.Clock, target.Clock);
        CopyValues(source.TopBar, target.TopBar);
        CopyValues(source.Dock, target.Dock);
        CopyValues(source.Taskbar, target.Taskbar);
        CopyValues(source.Appearance, target.Appearance);
    }

    /// <summary>The Dock values that need a rebuild (those read live left out).</summary>
    private static DockSettings WithoutLiveValues(DockSettings dock)
    {
        var copy = new DockSettings();
        CopyValues(dock, copy);
        copy.WindowPreviews = true;
        copy.Badges = true;
        return copy;
    }

    private static bool Same<T>(T a, T b) =>
        JsonSerializer.Serialize(a, JsonOptions) == JsonSerializer.Serialize(b, JsonOptions);

    private static void CopyValues<T>(T source, T target)
        where T : class
    {
        foreach (var property in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.CanRead && property.CanWrite)
            {
                property.SetValue(target, property.GetValue(source));
            }
        }
    }
}
