using WacUI.Core.Theme;

namespace WacUI.Core.Tests.Theme;

public class GlassTintTests
{
    [Theory]
    [InlineData(0x0FFFFFFFu)]
    [InlineData(0x66FFFFFFu)]
    [InlineData(0x03000000u)]
    public void Blend_AtZero_KeepsTheColour(uint argb) =>
        Assert.Equal(argb, GlassTint.Blend(argb, GlassTint.DarkFill, 0));

    [Theory]
    [InlineData(0x0FFFFFFFu, GlassTint.DarkFill, 0xF2262626u)]
    [InlineData(0x03000000u, GlassTint.DarkFill, 0xF2262626u)]
    [InlineData(0x66FFFFFFu, GlassTint.LightFill, 0xF2F4F4F4u)]
    public void Blend_AtHundred_IsTheFill(uint argb, uint fill, uint expected) =>
        Assert.Equal(expected, GlassTint.Blend(argb, fill, 100));

    [Fact]
    public void Blend_FaintWhiteSheenOverADarkFill_GivesADarkGrey()
    {
        // Premultiplied: half way, a nearly transparent white mostly takes the fill's colour.
        Assert.Equal(0x80333333u, GlassTint.Blend(0x0FFFFFFFu, GlassTint.DarkFill, 50));
    }

    [Fact]
    public void Blend_GetsMoreOpaqueStepByStep()
    {
        var previous = -1L;
        for (var percent = 0; percent <= 100; percent += 10)
        {
            var alpha = GlassTint.Blend(0x14FFFFFFu, GlassTint.LightFill, percent) >> 24;
            Assert.True(alpha > previous);
            previous = alpha;
        }
    }

    [Theory]
    [InlineData(-10, 0)]
    [InlineData(140, 100)]
    public void Blend_OutOfRange_IsClamped(int percent, int clamped) =>
        Assert.Equal(GlassTint.Blend(0x40FFFFFFu, GlassTint.DarkFill, clamped), GlassTint.Blend(0x40FFFFFFu, GlassTint.DarkFill, percent));
}
