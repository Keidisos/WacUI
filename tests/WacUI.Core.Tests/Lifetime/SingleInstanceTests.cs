using WacUI.Core.Lifetime;

namespace WacUI.Core.Tests.Lifetime;

public sealed class SingleInstanceTests
{
    private static string UniqueName() => @"Local\WacUI.Tests.Mutex." + Guid.NewGuid().ToString("N");

    [Fact]
    public void FirstInstance_OwnsTheMutex()
    {
        using var first = new SingleInstance(UniqueName());

        Assert.True(first.IsFirstInstance);
    }

    [Fact]
    public void SecondInstance_WithSameName_IsNotFirst()
    {
        var name = UniqueName();
        using var first = new SingleInstance(name);
        using var second = new SingleInstance(name);

        Assert.True(first.IsFirstInstance);
        Assert.False(second.IsFirstInstance);
    }

    [Fact]
    public void AfterFirstIsDisposed_NewInstanceBecomesFirst()
    {
        var name = UniqueName();
        new SingleInstance(name).Dispose();

        using var next = new SingleInstance(name);

        Assert.True(next.IsFirstInstance);
    }
}
