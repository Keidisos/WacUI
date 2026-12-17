namespace WacUI.Core.Theme;

/// <summary>
/// The tint drawn over the glass, made more opaque by the "opacity" setting: each colour moves
/// toward a near-opaque fill in the colours of the theme, as if that fill were laid over it.
/// </summary>
public static class GlassTint
{
    /// <summary>Alpha of the fill at 100 %: not fully opaque, so the material still shows a little.</summary>
    public const byte FillAlpha = 0xF2;

    /// <summary>Fill colour (RGB) of a dark theme.</summary>
    public const uint DarkFill = 0x262626;

    /// <summary>Fill colour (RGB) of a light theme.</summary>
    public const uint LightFill = 0xF4F4F4;

    /// <summary>
    /// <paramref name="argb"/> moved toward the fill by <paramref name="percent"/> (0: unchanged,
    /// 100: the fill). Mixed in premultiplied colours: a faint white sheen over a dark fill gives
    /// a dark grey, not a light one.
    /// </summary>
    public static uint Blend(uint argb, uint fillRgb, int percent)
    {
        var t = Math.Clamp(percent, 0, 100) / 100.0;
        if (t <= 0)
        {
            return argb;
        }

        var alpha = (argb >> 24) / 255.0;
        var fill = FillAlpha / 255.0;
        var mixed = alpha + (fill - alpha) * t;
        if (mixed <= 0)
        {
            return 0;
        }

        uint Channel(int shift)
        {
            var own = ((argb >> shift) & 0xFF) * alpha;
            var other = ((fillRgb >> shift) & 0xFF) * fill;
            return (uint)Math.Clamp(Math.Round((own + (other - own) * t) / mixed), 0, 255);
        }

        var a = (uint)Math.Clamp(Math.Round(mixed * 255), 0, 255);
        return (a << 24) | (Channel(16) << 16) | (Channel(8) << 8) | Channel(0);
    }
}
