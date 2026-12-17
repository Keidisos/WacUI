using WacUI.Core.Theme;

namespace WacUI.Core.Tests.Theme;

public class GlassStrengthTests
{
    [Theory]
    [InlineData(100, 255)]
    [InlineData(0, 0)]
    [InlineData(50, 180)]
    [InlineData(25, 128)]
    [InlineData(150, 255)]
    [InlineData(-5, 0)]
    public void FromPercent_FollowsASquareRoot(int percent, byte expected) =>
        Assert.Equal(expected, GlassStrength.FromPercent(percent));

    [Fact]
    public void FromPercent_NeverDecreases()
    {
        for (var percent = 1; percent <= 100; percent++)
        {
            Assert.True(GlassStrength.FromPercent(percent) >= GlassStrength.FromPercent(percent - 1));
        }
    }
}
