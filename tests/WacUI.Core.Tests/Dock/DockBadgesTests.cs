using WacUI.Core.Dock;

namespace WacUI.Core.Tests.Dock;

public class DockBadgesTests
{
    private static readonly Guid SystemFolder = new("1AC14E77-02E7-4E5D-B744-2EB1AE5198B7");

    private static string? KnownFolder(Guid id) => id == SystemFolder ? @"C:\Windows\System32" : null;

    [Theory]
    [InlineData(0, TaskbarProgressState.None)]
    [InlineData(1, TaskbarProgressState.Indeterminate)]
    [InlineData(2, TaskbarProgressState.Normal)]
    [InlineData(4, TaskbarProgressState.Error)]
    [InlineData(8, TaskbarProgressState.Paused)]
    [InlineData(6, TaskbarProgressState.Error)]
    public void StateFromFlags(long flags, TaskbarProgressState expected) =>
        Assert.Equal(expected, TaskbarProgress.StateFromFlags(flags));

    [Fact]
    public void Combine_NoProgress_IsNone()
    {
        var result = TaskbarProgress.Combine([default, new TaskbarProgress(TaskbarProgressState.None, 0.5)]);

        Assert.False(result.IsVisible);
    }

    [Fact]
    public void Combine_KeepsTheMostPressingStateAndAveragesTheValues()
    {
        var result = TaskbarProgress.Combine(
        [
            new TaskbarProgress(TaskbarProgressState.Normal, 0.2),
            new TaskbarProgress(TaskbarProgressState.Error, 0.6),
            new TaskbarProgress(TaskbarProgressState.Indeterminate, 0),
        ]);

        Assert.Equal(TaskbarProgressState.Error, result.State);
        Assert.Equal(0.4, result.Value, 3);
    }

    [Fact]
    public void Combine_OnlyIndeterminate_StaysIndeterminate()
    {
        var result = TaskbarProgress.Combine([new TaskbarProgress(TaskbarProgressState.Indeterminate, 0)]);

        Assert.True(result.IsIndeterminate);
    }

    [Fact]
    public void KeyFor_KnownFolderShortcut_IsTheExecutable()
    {
        var key = NotificationBadges.KeyFor(@"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe", KnownFolder);

        Assert.Equal(new AppKey(null, @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe"), key);
    }

    [Fact]
    public void KeyFor_UnknownFolder_IsNull() =>
        Assert.Null(NotificationBadges.KeyFor(@"{00000000-0000-0000-0000-000000000001}\App\app.exe", KnownFolder));

    [Fact]
    public void KeyFor_AppUserModelId()
    {
        Assert.Equal(new AppKey("MSEdge", null), NotificationBadges.KeyFor("MSEdge", KnownFolder));
        Assert.Null(NotificationBadges.KeyFor("  ", KnownFolder));
    }

    [Fact]
    public void CountFor_MatchesByIdOrByExecutable()
    {
        var powershell = new AppKey(null, @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe");
        var withId = new AppKey("Some.App", @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe");
        var edge = new AppKey("MSEdge", @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe");
        AppKey?[] sources = [powershell, powershell, new AppKey("MSEdge", null), null];

        Assert.Equal(2, NotificationBadges.CountFor(powershell, sources));
        Assert.Equal(2, NotificationBadges.CountFor(withId, sources));
        Assert.Equal(1, NotificationBadges.CountFor(edge, sources));
    }

    [Theory]
    [InlineData(0, "")]
    [InlineData(3, "3")]
    [InlineData(99, "99")]
    [InlineData(100, "99+")]
    public void Text(int count, string expected) => Assert.Equal(expected, NotificationBadges.Text(count));
}
