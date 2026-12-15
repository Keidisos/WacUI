using WacUI.Core.Dock;

namespace WacUI.Core.Tests.Dock;

public class DockGeometryTests
{
    private static DockGeometry Row(int icons, double baseSize = 40, double maxSize = 64, bool separator = true)
    {
        var slots = Enumerable.Repeat((baseSize, true), icons).ToList();
        if (separator)
        {
            slots.Insert(icons - 1, (13, false));
        }

        return new DockGeometry(slots, baseSize, maxSize, Spacing: 4);
    }

    [Fact]
    public void RestingWidth_AddsSlotsAndSpacing() =>
        Assert.Equal((3 * 40) + 13 + (3 * 4), Row(3).RestingWidth);

    [Fact]
    public void Sizes_AreRestingWhenPointerIsAway()
    {
        var row = Row(4);

        Assert.Equal(row.Slots.Select(s => s.Width), row.Sizes(double.NaN, 1));
    }

    [Fact]
    public void Sizes_MagnifyTheIconUnderThePointer_NotSeparators()
    {
        var row = new DockGeometry([(40, true), (13, false), (40, true)], 40, 64, 4);
        var firstCenter = -row.RestingWidth / 2 + 20;

        var sizes = row.Sizes(firstCenter, 1);

        Assert.Equal(64, sizes[0], 3);
        Assert.Equal(13, sizes[1]);
        Assert.InRange(sizes[2], 40, 64);
    }

    [Fact]
    public void MaxWidth_CoversEveryPointerPosition()
    {
        var row = Row(8);
        var max = row.MaxWidth();

        for (var p = -400.0; p <= 400; p += 7.3)
        {
            Assert.True(row.Width(row.Sizes(p, 1)) <= max + 1e-6);
        }

        Assert.True(max > row.RestingWidth);
    }

    [Fact]
    public void MaxWidth_IsRestingWidthWithoutMagnification()
    {
        var row = Row(5, maxSize: 40);

        Assert.Equal(row.RestingWidth, row.MaxWidth());
    }
}
