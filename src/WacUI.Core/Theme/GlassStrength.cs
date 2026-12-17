namespace WacUI.Core.Theme;

/// <summary>
/// How much of the Windows material covers the desktop for the "blur intensity" setting. The
/// material is faded rather than less blurred (Acrylic has no radius to set), and the sharp desktop
/// stands out quickly as it fades, so the curve is a square root: the blur stays dominant over the
/// upper half of the slider and gives way near the bottom.
/// </summary>
public static class GlassStrength
{
    /// <summary>Opacity (0 to 255) of the material for an intensity in percent.</summary>
    public static byte FromPercent(int percent) =>
        (byte)Math.Round(255 * Math.Sqrt(Math.Clamp(percent, 0, 100) / 100.0));
}
