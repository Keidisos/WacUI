using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using WacUI.Core.AutoHide;
using WacUI.Interop;

namespace WacUI.Services;

/// <summary>A bar that can slide out of the screen (TopBar, Dock). Rectangles are in physical pixels.</summary>
public interface IAutoHideSurface
{
    /// <summary>Resting area: the bar hides when an application window overlaps it.</summary>
    PixelRect CoverZone { get; }

    /// <summary>While the pointer is here the bar stays visible.</summary>
    PixelRect KeepZone { get; }

    /// <summary>Resting the pointer here brings the bar back.</summary>
    PixelRect EdgeZone { get; }

    /// <summary>A menu, popup or drag is open: never hide.</summary>
    bool IsBusy { get; }

    /// <summary>Places the window between shown (0) and fully off screen (1).</summary>
    void ApplyHideProgress(double progress);
}

/// <summary>
/// Drives one bar in overlap mode: feeds <see cref="AutoHidePolicy"/> with the window layout
/// (<see cref="OverlapWatcher"/>) and the pointer (cursor events, no polling), and slides the
/// window in and out. One controller per bar, so the TopBar and the Dock are independent.
/// </summary>
public sealed class AutoHideController
{
    private static readonly TimeSpan ShowDuration = TimeSpan.FromMilliseconds(180);
    private static readonly TimeSpan HideDuration = TimeSpan.FromMilliseconds(220);
    private static readonly TimeSpan TimerSlack = TimeSpan.FromMilliseconds(10);

    private readonly string _name;
    private readonly IAutoHideSurface _surface;
    private readonly OverlapWatcher _overlap;
    private readonly ILogger _logger;
    private readonly AutoHidePolicy _policy = new();
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private TimeSpan _due;
    private bool _running;
    private bool _suspended;
    private bool _covered;
    private bool _pointerAtEdge;

    // Slide animation (0 = shown, 1 = hidden).
    private double _progress;
    private double _from;
    private double _to;
    private TimeSpan _animationStart;
    private TimeSpan _animationDuration;
    private bool _animating;

    public AutoHideController(string name, IAutoHideSurface surface, OverlapWatcher overlap, ILogger logger)
    {
        _name = name;
        _surface = surface;
        _overlap = overlap;
        _logger = logger;
        _timer = new DispatcherTimer(DispatcherPriority.Normal);
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            Evaluate();
        };
    }

    /// <summary>Fully or partly off screen.</summary>
    public bool IsHidden => _progress > 0;

    /// <summary>Call on the UI thread once the window is placed.</summary>
    public void Start()
    {
        if (_running)
        {
            return;
        }

        _running = true;
        _overlap.Changed += OnOverlapChanged;
        _overlap.CursorMoved += OnCursorMoved;
        _overlap.Start();
        Evaluate();
    }

    public void Stop()
    {
        _running = false;
        _timer.Stop();
        _overlap.Changed -= OnOverlapChanged;
        _overlap.CursorMoved -= OnCursorMoved;
        StopAnimation();
    }

    /// <summary>Pauses everything (the window is hidden for a full-screen app), or resumes.</summary>
    public void Suspend(bool suspended)
    {
        _suspended = suspended;
        if (suspended)
        {
            _timer.Stop();
            StopAnimation();
        }
        else
        {
            Reapply();
            Evaluate();
        }
    }

    /// <summary>Re-places the window at its current progress (after a layout or monitor change).</summary>
    public void Reapply()
    {
        if (!_suspended)
        {
            _surface.ApplyHideProgress(_progress);
        }
    }

    /// <summary>Re-reads every fact (window layout, pointer, busy state) and acts on it.</summary>
    public void Evaluate()
    {
        if (!_running || _suspended)
        {
            return;
        }

        _covered = _overlap.IsCovered(_surface.CoverZone);
        var (x, y) = WindowInfo.GetCursorPosition();
        var input = new AutoHideInput(
            _covered,
            _surface.EdgeZone.Contains(x, y),
            _surface.KeepZone.Contains(x, y),
            _surface.IsBusy);

        if (input.PointerAtEdge != _pointerAtEdge)
        {
            _pointerAtEdge = input.PointerAtEdge;
            _logger.LogDebug("{Bar}: pointer {State} the reveal edge at ({X},{Y})", _name, _pointerAtEdge ? "on" : "off", x, y);
        }

        var wasVisible = _policy.IsVisible;
        var now = _clock.Elapsed;
        var wait = _policy.Update(input, now);
        Schedule(wait is null ? null : now + wait.Value);

        if (_policy.IsVisible != wasVisible)
        {
            _logger.LogDebug("{Bar} {State} (covered {Covered}, pointer at edge {Edge}, over bar {Over}, busy {Busy})",
                _name, _policy.IsVisible ? "shown" : "hidden", input.Covered, input.PointerAtEdge, input.PointerOverBar, input.Busy);
            AnimateTo(_policy.IsVisible ? 0 : 1);
        }
    }

    private void OnOverlapChanged(object? sender, EventArgs e) => Evaluate();

    private void OnCursorMoved()
    {
        // With nothing over the bar the pointer does not matter (the bar is always shown).
        if (_covered)
        {
            Evaluate();
        }
    }

    private void Schedule(TimeSpan? due)
    {
        if (due is null)
        {
            _timer.Stop();
            return;
        }

        // Cursor events come in hundreds per second: keep a running timer when its due time holds.
        if (_timer.IsEnabled && (due.Value - _due).Duration() < TimerSlack)
        {
            return;
        }

        _due = due.Value;
        _timer.Stop();
        _timer.Interval = (due.Value - _clock.Elapsed) + TimerSlack;
        _timer.Start();
    }

    // ----- Slide -----

    private void AnimateTo(double target)
    {
        StopAnimation();
        if (Math.Abs(_progress - target) < 0.001)
        {
            return;
        }

        _from = _progress;
        _to = target;
        var full = target > _progress ? HideDuration : ShowDuration;
        _animationDuration = full * Math.Abs(_to - _from);
        _animationStart = _clock.Elapsed;
        _animating = true;
        CompositionTarget.Rendering += OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        var t = _animationDuration <= TimeSpan.Zero
            ? 1
            : Math.Clamp((_clock.Elapsed - _animationStart) / _animationDuration, 0, 1);
        var eased = 1 - Math.Pow(1 - t, 3); // ease-out cubic
        _progress = _from + ((_to - _from) * eased);
        _surface.ApplyHideProgress(_progress);
        if (t >= 1)
        {
            _progress = _to;
            StopAnimation();
        }
    }

    private void StopAnimation()
    {
        if (_animating)
        {
            CompositionTarget.Rendering -= OnFrame;
            _animating = false;
        }
    }
}
