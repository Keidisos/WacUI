using System.Windows;
using System.Windows.Controls;
using WacUI.Core.Dock;
using WacUI.ViewModels;

namespace WacUI.Controls;

/// <summary>
/// Lays Dock items out in a row, bottom-aligned, growing the ones near the pointer (macOS-style
/// magnification). Distances are measured on the un-magnified layout around the panel centre,
/// which stays fixed, so items never "run away" from the pointer.
/// </summary>
public sealed class DockItemsPanel : Panel
{
    public static readonly DependencyProperty BaseSizeProperty = Register(nameof(BaseSize), 48.0);
    public static readonly DependencyProperty MaxSizeProperty = Register(nameof(MaxSize), 80.0);
    public static readonly DependencyProperty SpacingProperty = Register(nameof(Spacing), 4.0);
    public static readonly DependencyProperty SeparatorWidthProperty = Register(nameof(SeparatorWidth), 13.0);

    /// <summary>Pointer X relative to the panel centre, NaN when the pointer is away.</summary>
    public static readonly DependencyProperty PointerXProperty = Register(nameof(PointerX), double.NaN);

    /// <summary>0..1, animated when the pointer enters or leaves the Dock.</summary>
    public static readonly DependencyProperty IntensityProperty = Register(nameof(Intensity), 0.0);

    private double[] _widths = [];
    private double[] _heights = [];

    public double BaseSize
    {
        get => (double)GetValue(BaseSizeProperty);
        set => SetValue(BaseSizeProperty, value);
    }

    public double MaxSize
    {
        get => (double)GetValue(MaxSizeProperty);
        set => SetValue(MaxSizeProperty, value);
    }

    public double Spacing
    {
        get => (double)GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    public double SeparatorWidth
    {
        get => (double)GetValue(SeparatorWidthProperty);
        set => SetValue(SeparatorWidthProperty, value);
    }

    public double PointerX
    {
        get => (double)GetValue(PointerXProperty);
        set => SetValue(PointerXProperty, value);
    }

    public double Intensity
    {
        get => (double)GetValue(IntensityProperty);
        set => SetValue(IntensityProperty, value);
    }

    /// <summary>Index of the slot under <paramref name="x"/> (panel coordinates) in the un-magnified layout, for drops.</summary>
    public int SlotAt(double x)
    {
        var n = InternalChildren.Count;
        var left = (ActualWidth - TotalWidth()) / 2;
        for (var i = 0; i < n; i++)
        {
            var w = _widths.Length > i ? _widths[i] : BaseSize;
            if (x < left + w + (Spacing / 2))
            {
                return i;
            }

            left += w + Spacing;
        }

        return n;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var n = InternalChildren.Count;
        _widths = new double[n];
        _heights = new double[n];

        // Un-magnified slot centres, relative to the panel centre.
        var baseWidths = new double[n];
        for (var i = 0; i < n; i++)
        {
            baseWidths[i] = IsSeparator(InternalChildren[i]) ? SeparatorWidth : BaseSize;
        }

        var baseTotal = baseWidths.Sum() + (Spacing * Math.Max(0, n - 1));
        var maxScale = BaseSize > 0 ? MaxSize / BaseSize : 1;
        var range = BaseSize * 3;
        var x = -baseTotal / 2;

        for (var i = 0; i < n; i++)
        {
            var center = x + (baseWidths[i] / 2);
            x += baseWidths[i] + Spacing;

            if (IsSeparator(InternalChildren[i]))
            {
                _widths[i] = SeparatorWidth;
                _heights[i] = BaseSize;
            }
            else
            {
                var scale = double.IsNaN(PointerX) ? 1 : DockLogic.Magnification(PointerX - center, range, maxScale, Intensity);
                _widths[i] = _heights[i] = BaseSize * scale;
            }

            InternalChildren[i].Measure(new Size(_widths[i], _heights[i]));
        }

        return new Size(TotalWidth(), Math.Max(MaxSize, BaseSize));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var x = (finalSize.Width - TotalWidth()) / 2;
        for (var i = 0; i < InternalChildren.Count && i < _widths.Length; i++)
        {
            var child = InternalChildren[i];
            var y = IsSeparator(child)
                ? finalSize.Height - BaseSize
                : finalSize.Height - _heights[i];
            child.Arrange(new Rect(x, y, _widths[i], _heights[i]));
            x += _widths[i] + Spacing;
        }

        return finalSize;
    }

    private double TotalWidth() => _widths.Sum() + (Spacing * Math.Max(0, _widths.Length - 1));

    private static bool IsSeparator(UIElement child) =>
        child is FrameworkElement { DataContext: DockSeparatorViewModel };

    private static DependencyProperty Register(string name, double value) =>
        DependencyProperty.Register(name, typeof(double), typeof(DockItemsPanel),
            new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsMeasure));
}
