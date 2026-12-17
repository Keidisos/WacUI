using WacUI.Core.Dock;

namespace WacUI.Core.Tests.Dock;

public class EndTaskTests
{
    [Fact]
    public void SelectProcesses_EndsEachProcessOnce()
    {
        var pids = EndTask.SelectProcesses(
        [
            (1200, @"C:\Program Files\Mozilla Firefox\firefox.exe"),
            (1200, @"C:\Program Files\Mozilla Firefox\firefox.exe"),
            (1300, @"C:\Program Files\Mozilla Firefox\firefox.exe"),
        ], ownProcessId: 999);

        Assert.Equal([1200u, 1300u], pids);
    }

    [Theory]
    [InlineData(@"C:\Windows\explorer.exe")]
    [InlineData(@"C:\Windows\System32\ApplicationFrameHost.exe")]
    [InlineData(@"C:\Windows\SystemApps\ShellExperienceHost_cw5n1h2txyewy\ShellExperienceHost.exe")]
    [InlineData(@"C:\WINDOWS\EXPLORER.EXE")]
    [InlineData(null)]
    [InlineData("")]
    public void SelectProcesses_NeverEndsTheShellOrAnUnknownProcess(string? path)
    {
        Assert.Empty(EndTask.SelectProcesses([(1200, path)], ownProcessId: 999));
    }

    [Fact]
    public void SelectProcesses_NeverEndsWacUIOrSystemIds()
    {
        var pids = EndTask.SelectProcesses(
        [
            (999, @"C:\Users\me\AppData\Local\Programs\WacUI\WacUI.exe"),
            (0, @"C:\Tools\app.exe"),
            (4, @"C:\Tools\app.exe"),
            (1500, @"C:\Tools\app.exe"),
        ], ownProcessId: 999);

        Assert.Equal([1500u], pids);
    }
}
