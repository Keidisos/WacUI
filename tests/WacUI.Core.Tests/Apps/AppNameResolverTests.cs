using WacUI.Core.Apps;

namespace WacUI.Core.Tests.Apps;

public sealed class AppNameResolverTests
{
    [Fact]
    public void UsesFileDescription()
    {
        var resolver = new AppNameResolver(_ => "Visual Studio Code");

        Assert.Equal("Visual Studio Code", resolver.Resolve(@"C:\Apps\Code.exe", "README.md - WacUI"));
    }

    [Fact]
    public void FallsBackToFileName_WhenNoDescription()
    {
        var resolver = new AppNameResolver(_ => "  ");

        Assert.Equal("tool", resolver.Resolve(@"C:\bin\tool.exe", "Some window"));
    }

    [Fact]
    public void StoreApps_UseTheWindowTitle()
    {
        var resolver = new AppNameResolver(_ => "Application Frame Host");

        Assert.Equal("Calculatrice",
            resolver.Resolve(@"C:\Windows\System32\ApplicationFrameHost.exe", " Calculatrice "));
    }

    [Fact]
    public void UnknownProcess_UsesTheWindowTitle()
    {
        var resolver = new AppNameResolver(_ => null);

        Assert.Equal("Fenêtre", resolver.Resolve(null, "Fenêtre"));
        Assert.Equal(string.Empty, resolver.Resolve(null, null));
    }

    [Fact]
    public void DescriptionsAreCachedPerExecutable()
    {
        var calls = 0;
        var resolver = new AppNameResolver(_ => { calls++; return "App"; });

        resolver.Resolve(@"C:\a.exe", "x");
        resolver.Resolve(@"C:\A.EXE", "y");

        Assert.Equal(1, calls);
    }

    [Fact]
    public void DefaultResolver_ReadsRealVersionInfo()
    {
        var notepad = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "notepad.exe");
        if (!File.Exists(notepad))
        {
            return;
        }

        var name = new AppNameResolver().Resolve(notepad, "Sans titre - Bloc-notes");

        Assert.False(string.IsNullOrWhiteSpace(name));
        Assert.NotEqual("Sans titre - Bloc-notes", name);
    }
}
