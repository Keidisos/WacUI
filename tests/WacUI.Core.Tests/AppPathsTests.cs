using WacUI.Core;

namespace WacUI.Core.Tests;

public sealed class AppPathsTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), "WacUI.Tests." + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Root_IsWacUIFolderUnderLocalAppData()
    {
        var paths = new AppPaths(_tempRoot);

        Assert.Equal(Path.Combine(_tempRoot, "WacUI"), paths.Root);
        Assert.Equal(Path.Combine(_tempRoot, "WacUI", "logs"), paths.LogsDirectory);
        Assert.Equal(Path.Combine(_tempRoot, "WacUI", "logs", "wacui-.log"), paths.LogFilePattern);
        Assert.Equal(Path.Combine(_tempRoot, "WacUI", "cache", "launchpad"), paths.LaunchpadCacheDirectory);
    }

    [Fact]
    public void EnsureCreated_CreatesRootAndLogsDirectories()
    {
        var paths = new AppPaths(_tempRoot);

        paths.EnsureCreated();

        Assert.True(Directory.Exists(paths.Root));
        Assert.True(Directory.Exists(paths.LogsDirectory));
    }

    [Fact]
    public void ForCurrentUser_UsesLocalAppData()
    {
        var expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WacUI");

        Assert.Equal(expected, AppPaths.ForCurrentUser().Root);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_RejectsBlankRoot(string root)
    {
        Assert.Throws<ArgumentException>(() => new AppPaths(root));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }
}
