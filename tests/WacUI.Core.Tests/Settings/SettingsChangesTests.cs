using WacUI.Core.Settings;

namespace WacUI.Core.Tests.Settings;

public class SettingsChangesTests
{
    [Fact]
    public void Compare_SameSettings_IsNone()
    {
        var settings = new AppSettings();

        Assert.Equal(SettingsChange.None, SettingsChanges.Compare(settings, SettingsChanges.Clone(settings)));
    }

    [Fact]
    public void Compare_ReportsEachSection()
    {
        var before = new AppSettings();
        var after = SettingsChanges.Clone(before);
        after.Clock.ShowSeconds = true;
        after.TopBar.AllMonitors = false;
        after.Dock.IconSize = 48;

        Assert.Equal(SettingsChange.Clock | SettingsChange.TopBars | SettingsChange.Docks, SettingsChanges.Compare(before, after));
    }

    [Fact]
    public void Compare_NotificationAreaAlone_DoesNotRebuildTheTopBars()
    {
        var before = new AppSettings();
        var after = SettingsChanges.Clone(before);
        after.TopBar.NotificationArea = false;

        Assert.Equal(SettingsChange.NotificationArea, SettingsChanges.Compare(before, after));
    }

    [Fact]
    public void Compare_LiveDockOptions_DoNotRebuildTheDocks()
    {
        var before = new AppSettings();
        var after = SettingsChanges.Clone(before);
        after.Dock.WindowPreviews = false;
        var badges = SettingsChanges.Clone(before);
        badges.Dock.Badges = false;

        Assert.Equal(SettingsChange.DockLive, SettingsChanges.Compare(before, after));
        Assert.Equal(SettingsChange.DockLive, SettingsChanges.Compare(before, badges));
    }

    [Fact]
    public void CopyInto_CopiesDockPreviews()
    {
        var target = new AppSettings();
        var source = SettingsChanges.Clone(target);
        source.Dock.WindowPreviews = false;

        SettingsChanges.CopyInto(source, target);

        Assert.False(target.Dock.WindowPreviews);
    }

    [Fact]
    public void Compare_Taskbar()
    {
        var before = new AppSettings();
        var after = SettingsChanges.Clone(before);
        after.Taskbar.HideWindowsTaskbar = false;

        Assert.Equal(SettingsChange.Taskbar, SettingsChanges.Compare(before, after));
    }

    [Fact]
    public void Clone_IsDeep()
    {
        var settings = new AppSettings();
        var copy = SettingsChanges.Clone(settings);

        copy.Dock.IconSize = 80;
        copy.Clock.CustomFormat = "HH:mm";

        Assert.Equal(40, settings.Dock.IconSize);
        Assert.Null(settings.Clock.CustomFormat);
    }

    [Fact]
    public void CopyInto_KeepsTheSectionObjects()
    {
        var target = new AppSettings();
        var clock = target.Clock;
        var dock = target.Dock;
        var source = SettingsChanges.Clone(target);
        source.Clock.Use24Hour = false;
        source.Clock.CustomFormat = "HH:mm";
        source.Dock.Magnification = false;

        SettingsChanges.CopyInto(source, target);

        Assert.Same(clock, target.Clock);
        Assert.Same(dock, target.Dock);
        Assert.False(target.Clock.Use24Hour);
        Assert.Equal("HH:mm", target.Clock.CustomFormat);
        Assert.False(target.Dock.Magnification);
        Assert.Equal(SettingsChange.None, SettingsChanges.Compare(source, target));
    }
}
