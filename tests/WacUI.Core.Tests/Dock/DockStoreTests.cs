using Microsoft.Extensions.Logging.Abstractions;
using WacUI.Core.Dock;
using WacUI.Interop;

namespace WacUI.Core.Tests.Dock;

public sealed class DockStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "WacUI.Tests", Guid.NewGuid().ToString("N"));

    public DockStoreTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private DockStore Store => new(Path.Combine(_dir, "dock.json"), NullLogger<DockStore>.Instance);

    [Fact]
    public void Load_MissingFileGivesEmptyLayoutNotYetImported()
    {
        var layout = Store.Load();

        Assert.False(layout.TaskbarImported);
        Assert.Empty(layout.Pinned);
    }

    [Fact]
    public void SaveThenLoad_RoundTrips()
    {
        var layout = new DockLayout
        {
            TaskbarImported = true,
            Pinned = [new PinnedApp("Edge", @"C:\x\Edge.lnk", null, @"C:\Edge\msedge.exe", "MSEdge")],
        };

        Store.Save(layout);
        var loaded = Store.Load();

        Assert.True(loaded.TaskbarImported);
        Assert.Equal(layout.Pinned, loaded.Pinned);
    }

    [Fact]
    public void Stacks_RoundTripWithReadableOptions()
    {
        var layout = new DockLayout { Stacks = [new DockStack(@"C:\Users\me\Downloads", StackSort.Name, StackDisplay.Folder, StackView.List)] };

        Store.Save(layout);
        var json = File.ReadAllText(Path.Combine(_dir, "dock.json"));
        var loaded = Store.Load();

        Assert.Equal(layout.Stacks, loaded.Stacks);
        Assert.Contains("\"Folder\"", json);
        Assert.Contains("\"List\"", json);
    }

    [Fact]
    public void TrashOptions_RoundTrip_NullInAnOlderFile()
    {
        var layout = new DockLayout { Trash = new DockStack("shell:RecycleBinFolder", StackSort.Name, View: StackView.Grid) };

        Store.Save(layout);
        Assert.Equal(layout.Trash, Store.Load().Trash);

        File.WriteAllText(Path.Combine(_dir, "dock.json"), """{ "Pinned": [] }""");
        Assert.Null(Store.Load().Trash);
    }

    [Fact]
    public void Stacks_NullInAnOlderFile_EmptyStaysEmpty_BlankPathsDropped()
    {
        var path = Path.Combine(_dir, "dock.json");
        File.WriteAllText(path, """{ "Pinned": [] }""");
        Assert.Null(Store.Load().Stacks);

        File.WriteAllText(path, """{ "Stacks": [] }""");
        Assert.Empty(Store.Load().Stacks!);

        File.WriteAllText(path, """{ "Stacks": [ { "Path": "" }, { "Path": "C:\\D" } ] }""");
        var stack = Assert.Single(Store.Load().Stacks!);
        Assert.Equal(StackSort.DateAdded, stack.Sort);
    }

    [Fact]
    public void Load_InvalidJsonKeepsACopyAndResets()
    {
        File.WriteAllText(Path.Combine(_dir, "dock.json"), "{ not json");

        var layout = Store.Load();

        Assert.Empty(layout.Pinned);
        Assert.True(File.Exists(Path.Combine(_dir, "dock.json.invalid")));
    }

    [Fact]
    public void Load_DropsIncompletePins()
    {
        File.WriteAllText(Path.Combine(_dir, "dock.json"), """{ "Pinned": [ { "Name": "", "LaunchPath": "a" }, { "Name": "B", "LaunchPath": "b.exe" } ] }""");

        Assert.Equal("B", Assert.Single(Store.Load().Pinned).Name);
    }

    [Fact]
    public void Import_ReadsShortcutsOldestFirstAndSkipsUnknownTargets()
    {
        var older = Path.Combine(_dir, "Zed.lnk");
        var newer = Path.Combine(_dir, "Alpha.lnk");
        var broken = Path.Combine(_dir, "Broken.lnk");
        foreach (var f in new[] { older, newer, broken })
        {
            File.WriteAllText(f, "");
        }

        File.SetCreationTimeUtc(older, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        File.SetCreationTimeUtc(newer, new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        File.SetCreationTimeUtc(broken, new DateTime(2022, 1, 1, 0, 0, 0, DateTimeKind.Utc));

        ShellLinkInfo? Read(string path) => Path.GetFileName(path) switch
        {
            "Zed.lnk" => new ShellLinkInfo(@"C:\Zed\zed.exe", null, null, null),
            "Alpha.lnk" => new ShellLinkInfo(null, null, null, "Microsoft.Windows.Explorer"),
            _ => new ShellLinkInfo(@"C:\docs\readme.txt", null, null, null),
        };

        var pins = TaskbarPins.Import(_dir, Read);

        Assert.Equal(["Zed", "Alpha"], pins.Select(p => p.Name));
        Assert.Equal(@"C:\Zed\zed.exe", pins[0].TargetPath);
        Assert.Equal(older, pins[0].LaunchPath);
        Assert.Equal("Microsoft.Windows.Explorer", pins[1].AppUserModelId);
    }

    [Fact]
    public void Import_MissingFolderGivesNothing() =>
        Assert.Empty(TaskbarPins.Import(Path.Combine(_dir, "nope"), _ => null));
}
