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
    public void Compare_Appearance_RebuildsNothing()
    {
        var before = new AppSettings();
        var blur = SettingsChanges.Clone(before);
        blur.Appearance.BlurIntensity = 60;
        var tint = SettingsChanges.Clone(before);
        tint.Appearance.TintOpacity = 30;

        Assert.Equal(SettingsChange.Appearance, SettingsChanges.Compare(before, blur));
        Assert.Equal(SettingsChange.Appearance, SettingsChanges.Compare(before, tint));
    }

    [Fact]
    public void CopyInto_CopiesTheAppearance()
    {
        var target = new AppSettings();
        var appearance = target.Appearance;
        var source = SettingsChanges.Clone(target);
        source.Appearance.BlurIntensity = 40;
        source.Appearance.TintOpacity = 70;

        SettingsChanges.CopyInto(source, target);

        Assert.Same(appearance, target.Appearance);
        Assert.Equal(40, target.Appearance.BlurIntensity);
        Assert.Equal(70, target.Appearance.TintOpacity);
    }

    [Theory]
    [InlineData(-5, 0)]
    [InlineData(0, 0)]
    [InlineData(55, 55)]
    [InlineData(100, 100)]
    [InlineData(250, 100)]
    public void Appearance_Clamp_KeepsAPercentage(int value, int expected) =>
        Assert.Equal(expected, AppearanceSettings.Clamp(value));

    [Fact]
    public void Appearance_Defaults_AreTheFullMaterialAndTheLightestTint()
    {
        var appearance = new AppSettings().Appearance;

        Assert.Equal(100, appearance.BlurIntensity);
        Assert.Equal(0, appearance.TintOpacity);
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
