using Microsoft.Extensions.Logging.Abstractions;
using WacUI.Core.Settings;

namespace WacUI.Core.Tests.Settings;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "WacUI.Tests." + Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(_dir, "settings.json");

    private SettingsStore CreateStore() => new(FilePath, NullLogger<SettingsStore>.Instance);

    [Fact]
    public void Load_MissingFile_CreatesItWithDefaults()
    {
        var settings = CreateStore().Load();

        Assert.True(File.Exists(FilePath));
        Assert.True(settings.Clock.Use24Hour);
        Assert.True(settings.Clock.ShowDate);
        Assert.False(settings.Clock.ShowSeconds);
    }

    [Fact]
    public void SaveThenLoad_RoundTrips()
    {
        var store = CreateStore();
        store.Save(new AppSettings
        {
            Clock = new ClockSettings { Use24Hour = false, ShowSeconds = true, CustomFormat = "HH:mm" },
        });

        var loaded = store.Load();

        Assert.False(loaded.Clock.Use24Hour);
        Assert.True(loaded.Clock.ShowSeconds);
        Assert.Equal("HH:mm", loaded.Clock.CustomFormat);
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public void Load_AcceptsCommentsTrailingCommasAndAnyCase()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """
            {
              // hand-edited
              "clock": { "showSeconds": true, },
            }
            """);

        var loaded = CreateStore().Load();

        Assert.True(loaded.Clock.ShowSeconds);
        Assert.True(loaded.Clock.Use24Hour);
    }

    [Fact]
    public void Load_InvalidFile_ReturnsDefaults_AndKeepsACopy()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, "{ not json");

        var loaded = CreateStore().Load();

        Assert.True(loaded.Clock.Use24Hour);
        Assert.True(File.Exists(FilePath + ".invalid"));
        Assert.Equal("{ not json", File.ReadAllText(FilePath));
    }

    [Fact]
    public void Load_NullClockSection_IsReplacedByDefaults()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """{ "Clock": null }""");

        var loaded = CreateStore().Load();

        Assert.NotNull(loaded.Clock);
    }

    [Fact]
    public void Load_OldFileWithoutNewSections_GetsShellDefaults()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """{ "Clock": { "ShowSeconds": true } }""");

        var loaded = CreateStore().Load();

        Assert.True(loaded.TopBar.AutoHide);
        Assert.True(loaded.TopBar.AllMonitors);
        Assert.True(loaded.TopBar.NotificationArea);
        Assert.True(loaded.Dock.AllMonitors);
        Assert.True(loaded.Taskbar.HideWindowsTaskbar);
        Assert.Equal(100, loaded.Appearance.BlurIntensity);
        Assert.Equal(0, loaded.Appearance.TintOpacity);
    }

    [Fact]
    public void Load_AppearanceOutOfRange_IsBroughtBackToPercentages()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """{ "Appearance": { "BlurIntensity": 180, "TintOpacity": -20 } }""");

        var loaded = CreateStore().Load();

        Assert.Equal(100, loaded.Appearance.BlurIntensity);
        Assert.Equal(0, loaded.Appearance.TintOpacity);
    }

    [Fact]
    public void Load_NullAppearanceSection_IsReplacedByDefaults()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """{ "Appearance": null }""");

        var loaded = CreateStore().Load();

        Assert.Equal(100, loaded.Appearance.BlurIntensity);
    }

    [Fact]
    public void Load_CanKeepTheBarsOnThePrimaryMonitor()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath, """{ "topBar": { "allMonitors": false }, "dock": { "allMonitors": false } }""");

        var loaded = CreateStore().Load();

        Assert.False(loaded.TopBar.AllMonitors);
        Assert.False(loaded.Dock.AllMonitors);
        Assert.True(loaded.TopBar.AutoHide);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }
}
