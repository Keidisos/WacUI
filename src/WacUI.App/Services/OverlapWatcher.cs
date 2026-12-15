using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using WacUI.Core.AutoHide;
using WacUI.Interop;

namespace WacUI.Services;

/// <summary>
/// Where the application windows are on screen, for the auto-hiding bars. Refreshed from
/// window events (moves, resizes, minimise, show/hide), throttled so a window being dragged
/// costs at most one enumeration per <see cref="Throttle"/>; enumeration runs off the UI thread.
/// </summary>
public sealed class OverlapWatcher : IDisposable
{
    private static readonly TimeSpan Throttle = TimeSpan.FromMilliseconds(80);

    private readonly WindowEventsHook _hook;
    private readonly ILogger<OverlapWatcher> _logger;
    private readonly DispatcherTimer _timer;
    private bool _started;
    private bool _refreshing;
    private bool _again;

    public OverlapWatcher(WindowEventsHook hook, ILogger<OverlapWatcher> logger)
    {
        _hook = hook;
        _logger = logger;
        _timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = Throttle };
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            _ = RefreshAsync();
        };
    }

    /// <summary>Bounds of the visible, non-minimised application windows (physical pixels).</summary>
    public IReadOnlyList<PixelRect> Windows { get; private set; } = [];

    /// <summary>Raised on the UI thread when <see cref="Windows"/> changes.</summary>
    public event EventHandler? Changed;

    /// <summary>Raised on the UI thread on every mouse move (forwarded from the hook).</summary>
    public event Action? CursorMoved
    {
        add => _hook.CursorMoved += value;
        remove => _hook.CursorMoved -= value;
    }

    /// <summary>Call on the UI thread. Idempotent.</summary>
    public void Start()
    {
        if (_started)
        {
            return;
        }

        _started = true;
        _hook.WindowChanged += OnWindowChanged;
        _ = RefreshAsync();
    }

    public bool IsCovered(PixelRect zone) => Overlap.IsCovered(zone, Windows);

    private void OnWindowChanged(nint hwnd, WindowEventKind kind)
    {
        if (kind == WindowEventKind.Name)
        {
            return;
        }

        // Throttle, not debounce: a window dragged over a bar must hide it while it moves.
        if (!_timer.IsEnabled)
        {
            _timer.Start();
        }
    }

    private async Task RefreshAsync()
    {
        if (_refreshing)
        {
            _again = true;
            return;
        }

        _refreshing = true;
        try
        {
            do
            {
                _again = false;
                var windows = await Task.Run(TopLevelWindows.GetVisibleAppWindowBounds);
                if (!windows.SequenceEqual(Windows))
                {
                    Windows = windows;
                    Changed?.Invoke(this, EventArgs.Empty);
                }
            }
            while (_again);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read window positions");
        }
        finally
        {
            _refreshing = false;
        }
    }

    public void Dispose()
    {
        _timer.Stop();
        _hook.WindowChanged -= OnWindowChanged;
    }
}
