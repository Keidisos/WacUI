using WacUI.Interop;

namespace WacUI.Core.Dock;

/// <summary>Pure Dock rules (grouping, ordering, click behaviour, magnification).</summary>
public static class DockLogic
{
    /// <summary>
    /// Groups windows by application. <paramref name="windows"/> is in Z order, so each group
    /// lists its most recently used window first. Windows without any identity are skipped.
    /// </summary>
    public static IReadOnlyList<RunningApp> Group(IEnumerable<TopLevelWindow> windows)
    {
        var groups = new List<(AppKey Key, List<TopLevelWindow> Windows)>();
        foreach (var window in windows)
        {
            var key = AppKey.For(window);
            if (key.IsEmpty)
            {
                continue;
            }

            var index = groups.FindIndex(g => g.Key.Matches(key));
            if (index < 0)
            {
                groups.Add((key, [window]));
            }
            else
            {
                groups[index].Windows.Add(window);
            }
        }

        return groups.Select(g => new RunningApp(g.Key, g.Windows)).ToArray();
    }

    /// <summary>
    /// Dock content: pins in their order (with their windows if running), then running apps
    /// that are not pinned. Those keep the order in which they first appeared
    /// (<paramref name="previousOrder"/>) so icons do not jump when focus changes.
    /// </summary>
    public static IReadOnlyList<DockApp> Merge(
        IReadOnlyList<PinnedApp> pins,
        IReadOnlyList<RunningApp> running,
        IReadOnlyList<AppKey> previousOrder)
    {
        var result = new List<DockApp>(pins.Count + running.Count);
        var used = new bool[running.Count];

        foreach (var pin in pins)
        {
            var key = pin.Key;
            var index = -1;
            for (var i = 0; i < running.Count; i++)
            {
                if (!used[i] && key.Matches(running[i].Key))
                {
                    index = i;
                    break;
                }
            }

            if (index >= 0)
            {
                used[index] = true;
            }

            result.Add(new DockApp(key, pin, index >= 0 ? running[index] : null));
        }

        var unpinned = running.Where((_, i) => !used[i]).ToList();
        int Rank(RunningApp app)
        {
            for (var i = 0; i < previousOrder.Count; i++)
            {
                if (previousOrder[i].Matches(app.Key))
                {
                    return i;
                }
            }

            return int.MaxValue; // new apps go last
        }

        // Stable sort: new apps keep their relative (Z) order at the end.
        result.AddRange(unpinned
            .Select((app, i) => (app, i))
            .OrderBy(x => Rank(x.app))
            .ThenBy(x => x.i)
            .Select(x => new DockApp(x.app.Key, null, x.app)));

        return result;
    }

    /// <summary>
    /// What a left click does, like the Windows taskbar: launch if not running; otherwise bring
    /// the app forward; if it is already in front, cycle through its windows, or minimise it
    /// when it has only one.
    /// </summary>
    public static DockClickAction OnClick(RunningApp? app, nint foreground)
    {
        if (app is not { Windows.Count: > 0 })
        {
            return new DockClickAction(DockClickKind.Launch);
        }

        var inFront = app.Windows.Any(w => w.Handle == foreground);
        if (!inFront)
        {
            return new DockClickAction(DockClickKind.Activate, app.Main.Handle);
        }

        var visible = app.Windows.Where(w => !w.IsMinimized).ToList();
        if (visible.Count > 1)
        {
            // Z order: the last one is the least recently used.
            return new DockClickAction(DockClickKind.Activate, visible[^1].Handle);
        }

        return new DockClickAction(DockClickKind.Minimize, foreground);
    }

    /// <summary>
    /// Magnification factor of an icon whose centre is <paramref name="distance"/> DIP away from
    /// the pointer: <paramref name="maxScale"/> under the pointer, easing (cosine) to 1 at
    /// <paramref name="range"/>. <paramref name="intensity"/> (0..1) animates entering/leaving.
    /// </summary>
    public static double Magnification(double distance, double range, double maxScale, double intensity)
    {
        if (range <= 0 || maxScale <= 1 || intensity <= 0)
        {
            return 1;
        }

        var d = Math.Abs(distance);
        if (d >= range)
        {
            return 1;
        }

        var falloff = (Math.Cos(Math.PI * d / range) + 1) / 2;
        return 1 + ((maxScale - 1) * falloff * Math.Clamp(intensity, 0, 1));
    }

    /// <summary>Moves the pin at <paramref name="from"/> so it ends up at index <paramref name="to"/>.</summary>
    public static IReadOnlyList<PinnedApp> Move(IReadOnlyList<PinnedApp> pins, int from, int to)
    {
        if (from < 0 || from >= pins.Count)
        {
            return pins;
        }

        var list = pins.ToList();
        var item = list[from];
        list.RemoveAt(from);
        list.Insert(Math.Clamp(to, 0, list.Count), item);
        return list;
    }
}
