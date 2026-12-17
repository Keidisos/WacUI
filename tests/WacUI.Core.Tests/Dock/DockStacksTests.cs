using WacUI.Core.Dock;

namespace WacUI.Core.Tests.Dock;

public sealed class DockStacksTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "WacUI.Tests." + Guid.NewGuid().ToString("N"));

    public DockStacksTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(_dir, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static StackEntry Entry(string name, int created, int modified = 0, bool folder = false) =>
        new(@"C:\D\" + name, name, folder, new DateTime(2026, 1, 1).AddDays(created), new DateTime(2026, 1, 1).AddDays(modified));

    private string Touch(string name, DateTime created, FileAttributes attributes = FileAttributes.Normal)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, name);
        File.SetCreationTimeUtc(path, created);
        File.SetAttributes(path, attributes);
        return path;
    }

    [Fact]
    public void Defaults_AreTheDownloadsFolder()
    {
        var stacks = DockStacks.Defaults(@"C:\Users\me\Downloads");

        var stack = Assert.Single(stacks);
        Assert.Equal(@"C:\Users\me\Downloads", stack.Path);
        Assert.Equal(StackSort.DateAdded, stack.Sort);
        Assert.Equal(StackDisplay.Stack, stack.Display);
        Assert.Equal(StackView.Automatic, stack.View);
        Assert.Empty(DockStacks.Defaults(null));
    }

    [Theory]
    [InlineData(StackView.Automatic, 0, StackView.Fan)]
    [InlineData(StackView.Automatic, 10, StackView.Fan)]
    [InlineData(StackView.Automatic, 11, StackView.Grid)]
    [InlineData(StackView.List, 3, StackView.List)]
    [InlineData(StackView.Fan, 50, StackView.Fan)]
    [InlineData(StackView.Grid, 2, StackView.Grid)]
    public void ViewFor_AutomaticPicksAFanWhenItFits(StackView chosen, int count, StackView expected) =>
        Assert.Equal(expected, DockStacks.ViewFor(chosen, count));

    [Fact]
    public void Sort_DateAdded_NewestFirst()
    {
        var sorted = DockStacks.Sort([Entry("old", 1), Entry("new", 9), Entry("mid", 5)], StackSort.DateAdded);
        Assert.Equal(["new", "mid", "old"], sorted.Select(e => e.Name));
    }

    [Fact]
    public void Sort_DateModified_NewestFirst()
    {
        var sorted = DockStacks.Sort([Entry("a", 9, 1), Entry("b", 1, 9)], StackSort.DateModified);
        Assert.Equal(["b", "a"], sorted.Select(e => e.Name));
    }

    [Fact]
    public void Sort_Name_IsNaturalAndIgnoresCase()
    {
        var sorted = DockStacks.Sort([Entry("photo10.jpg", 0), Entry("Photo2.jpg", 0), Entry("album", 0), Entry("photo1.jpg", 0)], StackSort.Name);
        Assert.Equal(["album", "photo1.jpg", "Photo2.jpg", "photo10.jpg"], sorted.Select(e => e.Name));
    }

    [Fact]
    public void Sort_Kind_FoldersThenExtensionThenName()
    {
        var sorted = DockStacks.Sort(
            [Entry("b.zip", 0), Entry("z.pdf", 0), Entry("Docs", 0, folder: true), Entry("a.zip", 0), Entry("a.pdf", 0)],
            StackSort.Kind);
        Assert.Equal(["Docs", "a.pdf", "z.pdf", "a.zip", "b.zip"], sorted.Select(e => e.Name));
    }

    [Fact]
    public void Sort_KeepsTheShellIdsOfRecycleBinItems()
    {
        var deleted = Entry("deleted.txt", 1) with { ShellId = [1, 2, 3] };
        var sorted = DockStacks.Sort([Entry("other.txt", 9), deleted], StackSort.Name);
        Assert.Equal(new byte[] { 1, 2, 3 }, sorted[0].ShellId);
        Assert.Null(sorted[1].ShellId);
    }

    [Fact]
    public void Read_ListsVisibleItemsSortedAndCapped()
    {
        Touch("first.txt", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Touch("second.txt", new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc));
        Touch("third.txt", new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc));
        Touch("secret.txt", new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc), FileAttributes.Hidden);
        Directory.CreateDirectory(Path.Combine(_dir, "Folder"));

        var all = DockStacks.Read(_dir, StackSort.Name);
        Assert.True(all.FolderExists);
        Assert.Equal(["first.txt", "Folder", "second.txt", "third.txt"], all.Entries.Select(e => e.Name));
        Assert.True(all.Entries.Single(e => e.Name == "Folder").IsFolder);

        var capped = DockStacks.Read(_dir, StackSort.DateAdded, max: 2);
        Assert.Equal(4, capped.Total);
        Assert.Equal(2, capped.Hidden);
        Assert.Equal(2, capped.Entries.Count);
    }

    [Fact]
    public void Read_MissingFolder() =>
        Assert.False(DockStacks.Read(Path.Combine(_dir, "nope"), StackSort.Name).FolderExists);

    [Theory]
    [InlineData("report.pdf", FileAttributes.Normal, true)]
    [InlineData("setup.exe", FileAttributes.Archive, true)]
    [InlineData("Unconfirmed 123.crdownload", FileAttributes.Normal, false)]
    [InlineData("movie.mkv.part", FileAttributes.Normal, false)]
    [InlineData("data.tmp", FileAttributes.Normal, false)]
    [InlineData("~$report.docx", FileAttributes.Normal, false)]
    [InlineData("desktop.ini", FileAttributes.Normal, false)]
    [InlineData("thumbs.db", FileAttributes.Hidden, false)]
    [InlineData("", FileAttributes.Normal, false)]
    public void IsArrival_OnlyFinishedVisibleFiles(string name, FileAttributes attributes, bool expected) =>
        Assert.Equal(expected, DockStacks.IsArrival(name, attributes));

    [Theory]
    [InlineData(@"C:\a\file.txt", @"C:\Users\me\Downloads", false, false, true)]
    [InlineData(@"D:\a\file.txt", @"C:\Users\me\Downloads", false, false, false)]
    [InlineData(@"c:\a\file.txt", @"C:\Users\me\Downloads", false, false, true)]
    [InlineData(@"C:\a\file.txt", @"C:\Users\me\Downloads", true, false, false)]
    [InlineData(@"D:\a\file.txt", @"C:\Users\me\Downloads", false, true, true)]
    public void DropMoves_LikeFileExplorer(string source, string folder, bool ctrl, bool shift, bool expected) =>
        Assert.Equal(expected, DockStacks.DropMoves(source, folder, ctrl, shift));

    [Fact]
    public void Fan_RisesAndBendsRight()
    {
        var slots = DockStacks.Fan(6, step: 56, gap: 10);

        Assert.Equal(6, slots.Count);
        Assert.Equal(-(10 + 28), slots[0].Y, 3);
        for (var i = 1; i < slots.Count; i++)
        {
            Assert.Equal(-56, slots[i].Y - slots[i - 1].Y, 3);
            Assert.True(slots[i].X > slots[i - 1].X);
            Assert.True(slots[i].Angle > slots[i - 1].Angle);
        }

        Assert.InRange(slots[^1].Angle, 5, 25);
        Assert.Empty(DockStacks.Fan(0, 56, 10));
    }
}
