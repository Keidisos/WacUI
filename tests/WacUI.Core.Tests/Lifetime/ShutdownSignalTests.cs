using WacUI.Core.Lifetime;

namespace WacUI.Core.Tests.Lifetime;

public sealed class ShutdownSignalTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private static string UniqueName() => @"Local\WacUI.Tests.Shutdown." + Guid.NewGuid().ToString("N");

    [Fact]
    public void ProductionEventName_IsSessionLocal()
    {
        Assert.StartsWith(@"Local\", AppIdentity.ShutdownEventName);
    }

    [Fact]
    public async Task Requested_IsRaised_WhenAnotherHandleSignalsTheEvent()
    {
        var name = UniqueName();
        using var signal = new ShutdownSignal(name);
        var raised = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        signal.Requested += (_, _) => raised.TrySetResult();
        signal.Start();

        // Same thing tools/run-dev.ps1 does.
        Assert.True(EventWaitHandle.TryOpenExisting(name, out var external));
        using (external)
        {
            external.Set();
        }

        await raised.Task.WaitAsync(Timeout);
    }

    [Fact]
    public async Task Requested_IsNotRaised_WithoutSignal()
    {
        using var signal = new ShutdownSignal(UniqueName());
        var raised = false;
        signal.Requested += (_, _) => raised = true;
        signal.Start();

        await Task.Delay(200);

        Assert.False(raised);
    }

    [Fact]
    public void Start_AfterDispose_Throws()
    {
        var signal = new ShutdownSignal(UniqueName());
        signal.Dispose();

        Assert.Throws<ObjectDisposedException>(signal.Start);
    }
}
