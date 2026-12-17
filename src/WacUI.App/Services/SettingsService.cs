using System.IO;
using Microsoft.Extensions.Logging;
using WacUI.Core.Clock;
using WacUI.Core.Settings;
using WacUI.Interop;
using WacUI.Themes;
using WacUI.ViewModels;

namespace WacUI.Services;

/// <summary>
/// Saves the settings changed in the settings window and applies them at once: the clock is
/// redrawn, the bars concerned are rebuilt, the taskbar and the notification area follow.
/// </summary>
public sealed class SettingsService(
    AppSettings settings,
    SettingsStore store,
    ShellBarsManager bars,
    TaskbarHider taskbar,
    NotificationAreaService tray,
    WindowEventsHook windowEvents,
    ClockService clock,
    DockViewModel dock,
    ThemeManager themes,
    ILogger<SettingsService> logger)
{
    /// <summary>A copy of the current settings, to edit.</summary>
    public AppSettings Snapshot() => SettingsChanges.Clone(settings);

    /// <summary>
    /// Shows a blur intensity and a tint opacity at once, without saving them (a slider being
    /// moved): <see cref="Apply"/> saves them a moment later. UI thread.
    /// </summary>
    public void PreviewAppearance(int blurIntensity, int tintOpacity) => themes.ApplyAppearance(blurIntensity, tintOpacity);

    /// <summary>Makes <paramref name="edited"/> the current settings: saved, then applied. UI thread.</summary>
    public void Apply(AppSettings edited)
    {
        var change = SettingsChanges.Compare(settings, edited);
        if (change == SettingsChange.None)
        {
            return;
        }

        // In place: every service keeps its reference to its section and sees the new values.
        SettingsChanges.CopyInto(edited, settings);
        try
        {
            store.Save(settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not save the settings to {Path}", store.FilePath);
        }

        logger.LogInformation("Settings changed: {Change}", change);

        if (change.HasFlag(SettingsChange.Clock))
        {
            clock.Start(settings.Clock.ShowSeconds);
            clock.Refresh();
        }

        if (change.HasFlag(SettingsChange.Appearance))
        {
            themes.ApplyAppearance(settings.Appearance.BlurIntensity, settings.Appearance.TintOpacity);
        }

        if (change.HasFlag(SettingsChange.Taskbar))
        {
            taskbar.Apply();
        }

        if (change.HasFlag(SettingsChange.NotificationArea))
        {
            tray.Apply();
        }

        if (change.HasFlag(SettingsChange.Docks))
        {
            dock.ApplySettings();
        }

        if (change.HasFlag(SettingsChange.DockLive))
        {
            dock.UpdateBadges();
        }

        if (change.HasFlag(SettingsChange.TopBars) || change.HasFlag(SettingsChange.Docks))
        {
            // Window moves and cursor moves are only followed while a bar uses overlap mode.
            windowEvents.SetTrackLayout(settings.TopBar.AutoHide || settings.Dock.AutoHide);
            bars.Rebuild(change.HasFlag(SettingsChange.TopBars), change.HasFlag(SettingsChange.Docks));
        }
    }
}
