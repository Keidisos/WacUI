namespace WacUI.Core.AutoHide;

/// <summary>What a bar knows at one moment.</summary>
/// <param name="Covered">An application window overlaps the bar's resting area.</param>
/// <param name="PointerAtEdge">The pointer touches the screen edge the bar comes from.</param>
/// <param name="PointerOverBar">The pointer is on the bar (or between it and its screen edge).</param>
/// <param name="Busy">The bar is in use: a menu, popup or drag is open.</param>
public readonly record struct AutoHideInput(bool Covered, bool PointerAtEdge, bool PointerOverBar, bool Busy);

/// <summary>
/// "Overlap" auto-hide (intelligent hiding): a bar stays visible while no window overlaps it,
/// slides away when one does, and comes back while the pointer rests on its screen edge.
/// Pure state machine: the caller supplies the facts and the time, and calls
/// <see cref="Update"/> again after the returned delay (dwell/grace timers).
/// </summary>
public sealed class AutoHidePolicy(TimeSpan revealDelay, TimeSpan hideDelay)
{
    private TimeSpan? _atEdgeSince;
    private TimeSpan? _awaySince;

    public static readonly TimeSpan DefaultRevealDelay = TimeSpan.FromMilliseconds(200);
    public static readonly TimeSpan DefaultHideDelay = TimeSpan.FromMilliseconds(350);

    public AutoHidePolicy()
        : this(DefaultRevealDelay, DefaultHideDelay)
    {
    }

    public bool IsVisible { get; private set; } = true;

    /// <summary>
    /// Applies the facts at time <paramref name="now"/>. Returns how long to wait before
    /// calling again (a reveal dwell or hide grace period is running), or null.
    /// </summary>
    public TimeSpan? Update(AutoHideInput input, TimeSpan now)
    {
        if (!input.Covered || input.Busy)
        {
            Show();
            return null;
        }

        if (IsVisible)
        {
            _atEdgeSince = null;
            if (input.PointerOverBar || input.PointerAtEdge)
            {
                _awaySince = null;
                return null;
            }

            _awaySince ??= now;
            var grace = _awaySince.Value + hideDelay - now;
            if (grace > TimeSpan.Zero)
            {
                return grace;
            }

            IsVisible = false;
            _awaySince = null;
            return null;
        }

        _awaySince = null;
        if (!input.PointerAtEdge)
        {
            _atEdgeSince = null;
            return null;
        }

        _atEdgeSince ??= now;
        var dwell = _atEdgeSince.Value + revealDelay - now;
        if (dwell > TimeSpan.Zero)
        {
            return dwell;
        }

        Show();
        return null;
    }

    /// <summary>Starts hidden or visible, without delays (e.g. at start-up).</summary>
    public void Reset(bool visible)
    {
        IsVisible = visible;
        _atEdgeSince = _awaySince = null;
    }

    private void Show()
    {
        IsVisible = true;
        _atEdgeSince = _awaySince = null;
    }
}

/// <summary>Overlap test between a bar's resting area and the application windows on screen.</summary>
public static class Overlap
{
    /// <summary>
    /// True if a window shares area with <paramref name="zone"/>. Windows merely touching it
    /// (a maximised window stops at the edge of a reserved bar) do not count.
    /// </summary>
    public static bool IsCovered(Interop.PixelRect zone, IEnumerable<Interop.PixelRect> windows) =>
        windows.Any(zone.Intersects);
}
