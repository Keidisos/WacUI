using WacUI.Core.AutoHide;
using WacUI.Interop;

namespace WacUI.Core.Tests.AutoHide;

public class AutoHidePolicyTests
{
    private static readonly TimeSpan Reveal = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan Hide = TimeSpan.FromMilliseconds(350);

    private static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);

    private static AutoHideInput Facts(bool covered = false, bool atEdge = false, bool overBar = false, bool busy = false) =>
        new(covered, atEdge, overBar, busy);

    [Fact]
    public void StaysVisible_WhenNothingOverlaps()
    {
        var policy = new AutoHidePolicy(Reveal, Hide);

        Assert.Null(policy.Update(Facts(), Ms(0)));
        Assert.True(policy.IsVisible);
    }

    [Fact]
    public void Hides_AfterGracePeriod_WhenCovered()
    {
        var policy = new AutoHidePolicy(Reveal, Hide);

        Assert.Equal(Hide, policy.Update(Facts(covered: true), Ms(0)));
        Assert.True(policy.IsVisible);
        Assert.Equal(Ms(150), policy.Update(Facts(covered: true), Ms(200)));
        Assert.Null(policy.Update(Facts(covered: true), Ms(350)));
        Assert.False(policy.IsVisible);
    }

    [Fact]
    public void StaysVisible_WhilePointerIsOverBar()
    {
        var policy = new AutoHidePolicy(Reveal, Hide);

        Assert.Null(policy.Update(Facts(covered: true, overBar: true), Ms(0)));
        Assert.Null(policy.Update(Facts(covered: true, overBar: true), Ms(5000)));
        Assert.True(policy.IsVisible);
    }

    [Fact]
    public void GracePeriodRestarts_WhenPointerComesBack()
    {
        var policy = new AutoHidePolicy(Reveal, Hide);

        policy.Update(Facts(covered: true), Ms(0));
        policy.Update(Facts(covered: true, overBar: true), Ms(300));
        Assert.Equal(Hide, policy.Update(Facts(covered: true), Ms(400)));
        Assert.True(policy.IsVisible);
    }

    [Fact]
    public void Shows_AtOnce_WhenTheOverlapEnds()
    {
        var policy = new AutoHidePolicy(Reveal, Hide);
        policy.Reset(visible: false);

        Assert.Null(policy.Update(Facts(covered: false), Ms(0)));
        Assert.True(policy.IsVisible);
    }

    [Fact]
    public void Reveals_AfterDwellAtEdge()
    {
        var policy = new AutoHidePolicy(Reveal, Hide);
        policy.Reset(visible: false);

        Assert.Equal(Reveal, policy.Update(Facts(covered: true, atEdge: true), Ms(0)));
        Assert.False(policy.IsVisible);
        Assert.Null(policy.Update(Facts(covered: true, atEdge: true), Ms(200)));
        Assert.True(policy.IsVisible);
    }

    [Fact]
    public void DoesNotReveal_WhenPointerOnlyBrushesTheEdge()
    {
        var policy = new AutoHidePolicy(Reveal, Hide);
        policy.Reset(visible: false);

        policy.Update(Facts(covered: true, atEdge: true), Ms(0));
        Assert.Null(policy.Update(Facts(covered: true), Ms(100)));
        Assert.Equal(Reveal, policy.Update(Facts(covered: true, atEdge: true), Ms(150)));
        Assert.False(policy.IsVisible);
    }

    [Fact]
    public void HidesAgain_WhenPointerLeavesRevealedBar()
    {
        var policy = new AutoHidePolicy(Reveal, Hide);
        policy.Reset(visible: false);
        policy.Update(Facts(covered: true, atEdge: true), Ms(0));
        policy.Update(Facts(covered: true, atEdge: true), Ms(200));

        Assert.Null(policy.Update(Facts(covered: true, overBar: true), Ms(500)));
        Assert.Equal(Hide, policy.Update(Facts(covered: true), Ms(1000)));
        policy.Update(Facts(covered: true), Ms(1350));
        Assert.False(policy.IsVisible);
    }

    [Fact]
    public void NeverHides_WhileBusy()
    {
        var policy = new AutoHidePolicy(Reveal, Hide);

        Assert.Null(policy.Update(Facts(covered: true, busy: true), Ms(0)));
        Assert.Null(policy.Update(Facts(covered: true, busy: true), Ms(10_000)));
        Assert.True(policy.IsVisible);
    }

    [Fact]
    public void Overlap_IgnoresTouchingWindows()
    {
        var bar = new PixelRect(0, 0, 1920, 28);

        Assert.False(Overlap.IsCovered(bar, [new PixelRect(0, 28, 1920, 1032)]));
        Assert.True(Overlap.IsCovered(bar, [new PixelRect(0, 27, 1920, 1032)]));
        Assert.False(Overlap.IsCovered(bar, []));
    }

    [Fact]
    public void Overlap_CountsPartialOverlap()
    {
        var shelf = new PixelRect(700, 960, 1220, 1026);

        Assert.True(Overlap.IsCovered(shelf, [new PixelRect(100, 100, 800, 1000)]));
        Assert.False(Overlap.IsCovered(shelf, [new PixelRect(100, 100, 700, 1000)]));
    }
}
