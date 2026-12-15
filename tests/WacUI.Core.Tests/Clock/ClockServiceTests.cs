using Microsoft.Extensions.Time.Testing;
using WacUI.Core.Clock;

namespace WacUI.Core.Tests.Clock;

public sealed class ClockServiceTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 15, 15, 1, 42, 500, TimeSpan.Zero);

    [Fact]
    public void DelayUntilNextTick_Minute_ReachesNextMinuteBoundary()
    {
        var delay = ClockService.DelayUntilNextTick(Start, includeSeconds: false);

        var next = Start + delay;
        Assert.Equal(15, next.Hour);
        Assert.Equal(2, next.Minute);
        Assert.Equal(0, next.Second);
        Assert.InRange(delay, TimeSpan.FromSeconds(17.5), TimeSpan.FromSeconds(17.6));
    }

    [Fact]
    public void DelayUntilNextTick_Second_ReachesNextSecondBoundary()
    {
        var delay = ClockService.DelayUntilNextTick(Start, includeSeconds: true);

        Assert.Equal(43, (Start + delay).Second);
        Assert.InRange(delay, TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(600));
    }

    [Fact]
    public void Tick_IsRaisedOncePerMinute_AtTheBoundary()
    {
        var time = new FakeTimeProvider(Start);
        using var clock = new ClockService(time);
        var ticks = new List<DateTimeOffset>();
        clock.Tick += (_, now) => ticks.Add(now);
        clock.Start(includeSeconds: false);

        time.Advance(TimeSpan.FromSeconds(17));
        Assert.Empty(ticks);

        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Single(ticks);
        Assert.Equal(2, ticks[0].Minute);

        time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(2, ticks.Count);
        Assert.Equal(3, ticks[1].Minute);
    }

    [Fact]
    public void Refresh_RaisesTickImmediately()
    {
        var time = new FakeTimeProvider(Start);
        using var clock = new ClockService(time);
        var count = 0;
        clock.Tick += (_, _) => count++;
        clock.Start(includeSeconds: false);

        clock.Refresh();

        Assert.Equal(1, count);
    }

    [Fact]
    public void NoTicks_AfterDispose()
    {
        var time = new FakeTimeProvider(Start);
        var clock = new ClockService(time);
        var count = 0;
        clock.Tick += (_, _) => count++;
        clock.Start(includeSeconds: false);

        clock.Dispose();
        time.Advance(TimeSpan.FromMinutes(5));

        Assert.Equal(0, count);
    }
}
