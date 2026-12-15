using WacUI.Core.Dock;
using WacUI.Interop;

namespace WacUI.Core.Tests.Dock;

public sealed class DockLogicTests
{
    private const string Code = @"C:\Program Files\Microsoft VS Code\Code.exe";
    private const string Notepad = @"C:\Windows\System32\notepad.exe";
    private const string Terminal = "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App";

    private static TopLevelWindow Win(nint handle, string? path, string? aumid = null, bool minimized = false) =>
        new(handle, $"window {handle}", 1, path, aumid, minimized);

    [Fact]
    public void AppKey_MatchesSameExeIgnoringCase() =>
        Assert.True(AppKey.For(null, Code).Matches(AppKey.For(null, Code.ToUpperInvariant())));

    [Fact]
    public void AppKey_PrefersAumidWhenBothHaveOne() =>
        Assert.False(AppKey.For("A", Code).Matches(AppKey.For("B", Code)));

    [Fact]
    public void AppKey_FallsBackToExeWhenOneSideHasNoAumid() =>
        Assert.True(AppKey.For("MSEdge", Code).Matches(AppKey.For(null, Code)));

    [Fact]
    public void AppKey_ExplorerWindowsMatchTheFileExplorerPin()
    {
        var window = AppKey.For(null, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
        Assert.True(window.Matches(AppKey.For("Microsoft.Windows.Explorer", null)));
    }

    [Fact]
    public void Group_KeepsZOrderInsideEachApp()
    {
        var groups = DockLogic.Group([Win(1, Code), Win(2, Notepad), Win(3, Code)]);

        Assert.Equal(2, groups.Count);
        Assert.Equal([1, 3], groups[0].Windows.Select(w => (int)w.Handle));
        Assert.Equal(2, (int)groups[1].Main.Handle);
    }

    [Fact]
    public void Group_SkipsWindowsWithoutIdentity() =>
        Assert.Empty(DockLogic.Group([Win(1, null)]));

    [Fact]
    public void Merge_PinsFirstWithTheirWindowsThenOtherRunningApps()
    {
        var pins = new[] { new PinnedApp("Notepad", Notepad, TargetPath: Notepad), new PinnedApp("Terminal", "x", AppUserModelId: Terminal) };
        var running = DockLogic.Group([Win(1, Code), Win(2, Notepad)]);

        var items = DockLogic.Merge(pins, running, []);

        Assert.Equal(3, items.Count);
        Assert.True(items[0].IsPinned && items[0].IsRunning);
        Assert.True(items[1].IsPinned && !items[1].IsRunning);
        Assert.True(!items[2].IsPinned && items[2].IsRunning);
        Assert.Equal(Code, items[2].Key.ExePath);
    }

    [Fact]
    public void Merge_UnpinnedAppsKeepTheirPreviousOrder()
    {
        // Z order changed (Notepad now in front) but the Dock keeps Code first.
        var running = DockLogic.Group([Win(2, Notepad), Win(1, Code)]);
        var previous = new[] { AppKey.For(null, Code), AppKey.For(null, Notepad) };

        var items = DockLogic.Merge([], running, previous);

        Assert.Equal([Code, Notepad], items.Select(i => i.Key.ExePath));
    }

    [Fact]
    public void Merge_NewAppsGoLast()
    {
        var running = DockLogic.Group([Win(2, Notepad), Win(1, Code)]);

        var items = DockLogic.Merge([], running, [AppKey.For(null, Code)]);

        Assert.Equal([Code, Notepad], items.Select(i => i.Key.ExePath));
    }

    [Fact]
    public void Click_LaunchesWhenNotRunning() =>
        Assert.Equal(DockClickKind.Launch, DockLogic.OnClick(null, 0).Kind);

    [Fact]
    public void Click_ActivatesMostRecentWindowWhenInBackground()
    {
        var app = DockLogic.Group([Win(1, Code), Win(3, Code)])[0];

        var action = DockLogic.OnClick(app, foreground: 99);

        Assert.Equal(new DockClickAction(DockClickKind.Activate, 1), action);
    }

    [Fact]
    public void Click_MinimizesSingleWindowInFront()
    {
        var app = DockLogic.Group([Win(1, Code)])[0];

        Assert.Equal(new DockClickAction(DockClickKind.Minimize, 1), DockLogic.OnClick(app, foreground: 1));
    }

    [Fact]
    public void Click_CyclesWindowsWhenAppIsInFront()
    {
        var app = DockLogic.Group([Win(1, Code), Win(2, Code), Win(3, Code, minimized: true)])[0];

        // Least recently used visible window comes forward; minimised ones are skipped.
        Assert.Equal(new DockClickAction(DockClickKind.Activate, 2), DockLogic.OnClick(app, foreground: 1));
    }

    [Fact]
    public void Click_RestoresMinimizedApp()
    {
        var app = DockLogic.Group([Win(1, Code, minimized: true)])[0];

        Assert.Equal(new DockClickAction(DockClickKind.Activate, 1), DockLogic.OnClick(app, foreground: 42));
    }

    [Theory]
    [InlineData(0, 1.6)]
    [InlineData(150, 1.0)]
    [InlineData(500, 1.0)]
    [InlineData(75, 1.3)]
    public void Magnification_EasesFromPointerToRange(double distance, double expected) =>
        Assert.Equal(expected, DockLogic.Magnification(distance, range: 150, maxScale: 1.6, intensity: 1), 3);

    [Fact]
    public void Magnification_FollowsIntensity() =>
        Assert.Equal(1.3, DockLogic.Magnification(0, 150, 1.6, intensity: 0.5), 3);

    [Fact]
    public void Magnification_DisabledWhenMaxScaleIsOne() =>
        Assert.Equal(1, DockLogic.Magnification(0, 150, 1, 1));

    [Theory]
    [InlineData(0, 2, "B,C,A")]
    [InlineData(2, 0, "C,A,B")]
    [InlineData(1, 1, "A,B,C")]
    [InlineData(5, 0, "A,B,C")]
    public void Move_ReordersPins(int from, int to, string expected)
    {
        var pins = new[] { "A", "B", "C" }.Select(n => new PinnedApp(n, n + ".exe")).ToArray();

        Assert.Equal(expected, string.Join(",", DockLogic.Move(pins, from, to).Select(p => p.Name)));
    }
}
