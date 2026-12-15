using WacUI.Core.Common;

namespace WacUI.Core.Tests.Common;

public sealed class CoalescedActionTests
{
    [Fact]
    public async Task BurstOfRequests_RunsOnce()
    {
        var count = 0;
        var done = new TaskCompletionSource();
        var action = new CoalescedAction(() => { Interlocked.Increment(ref count); done.TrySetResult(); }, TimeSpan.FromMilliseconds(50));

        for (var i = 0; i < 20; i++)
        {
            action.Request();
        }

        await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(150);
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task RequestAfterRun_RunsAgain()
    {
        var count = 0;
        var action = new CoalescedAction(() => Interlocked.Increment(ref count), TimeSpan.FromMilliseconds(10));

        action.Request();
        await WaitUntil(() => Volatile.Read(ref count) == 1);
        action.Request();
        await WaitUntil(() => Volatile.Read(ref count) == 2);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "timed out");
            await Task.Delay(10);
        }
    }
}
