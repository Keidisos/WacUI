namespace WacUI.Core.Dock;

/// <summary>
/// Sizes of the Dock row, in DIP: resting widths of the slots (icons and separators), and the
/// magnified sizes around a pointer. Shared by the layout panel and the window sizing so the
/// window is always exactly wide enough for the widest magnified row.
/// </summary>
/// <param name="Slots">Resting width of each slot, and whether it magnifies (icons) or not (separators).</param>
public sealed record DockGeometry(IReadOnlyList<(double Width, bool Magnifies)> Slots, double BaseSize, double MaxSize, double Spacing)
{
    /// <summary>Magnification reaches this many resting icon widths on each side of the pointer.</summary>
    public const double RangeInIcons = 3;

    public double Range => BaseSize * RangeInIcons;

    public double MaxScale => BaseSize > 0 ? Math.Max(1, MaxSize / BaseSize) : 1;

    /// <summary>Width of the row at rest.</summary>
    public double RestingWidth => Slots.Sum(s => s.Width) + (Spacing * Math.Max(0, Slots.Count - 1));

    /// <summary>
    /// Width of each slot with the pointer at <paramref name="pointerX"/> (relative to the row
    /// centre, NaN when away). Distances are measured on the resting layout, which keeps the
    /// row stable under the pointer.
    /// </summary>
    public double[] Sizes(double pointerX, double intensity)
    {
        var sizes = new double[Slots.Count];
        var x = -RestingWidth / 2;
        for (var i = 0; i < Slots.Count; i++)
        {
            var (width, magnifies) = Slots[i];
            var center = x + (width / 2);
            x += width + Spacing;
            sizes[i] = magnifies && !double.IsNaN(pointerX)
                ? width * DockLogic.Magnification(pointerX - center, Range, MaxScale, intensity)
                : width;
        }

        return sizes;
    }

    public double Width(double[] sizes) => sizes.Sum() + (Spacing * Math.Max(0, sizes.Length - 1));

    /// <summary>Widest the row can get, whatever the pointer position (fully magnified).</summary>
    public double MaxWidth()
    {
        var max = RestingWidth;
        if (MaxScale <= 1 || Slots.Count == 0)
        {
            return max;
        }

        // The width is a smooth function of the pointer: a 1 DIP sweep finds its maximum.
        var half = (RestingWidth / 2) + Range;
        for (var p = -half; p <= half; p += 1)
        {
            max = Math.Max(max, Width(Sizes(p, 1)));
        }

        return max;
    }
}
