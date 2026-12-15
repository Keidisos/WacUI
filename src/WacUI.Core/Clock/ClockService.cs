namespace WacUI.Core.Clock;

/// <summary>
/// Raises <see cref="Tick"/> exactly when the displayed time changes (start of each
/// minute, or each second), using a single one-shot timer: no polling.
/// </summary>
public sealed class ClockService(TimeProvider timeProvider) : IDisposable
{
    // Fire slightly after the boundary so the new minute is always visible.
    private static readonly TimeSpan BoundaryMargin = TimeSpan.FromMilliseconds(15);

    private readonly object _gate = new();
    private ITimer? _timer;
    private bool _includeSeconds;
    private bool _disposed;

    /// <summary>Raised on a thread-pool thread with the current local time.</summary>
    public event EventHandler<DateTimeOffset>? Tick;

    public DateTimeOffset Now => timeProvider.GetLocalNow();

    public void Start(bool includeSeconds)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _includeSeconds = includeSeconds;
            ScheduleNext();
        }
    }

    /// <summary>Re-reads the time now (system clock changed, resume from sleep).</summary>
    public void Refresh()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            ScheduleNext();
        }
        Tick?.Invoke(this, Now);
    }

    public static TimeSpan DelayUntilNextTick(DateTimeOffset now, bool includeSeconds)
    {
        var intoPeriod = includeSeconds
            ? TimeSpan.FromTicks(now.Ticks % TimeSpan.TicksPerSecond)
            : TimeSpan.FromTicks(now.Ticks % TimeSpan.TicksPerMinute);
        var period = includeSeconds ? TimeSpan.FromSeconds(1) : TimeSpan.FromMinutes(1);
        return period - intoPeriod + BoundaryMargin;
    }

    private void ScheduleNext()
    {
        _timer?.Dispose();
        var delay = DelayUntilNextTick(Now, _includeSeconds);
        _timer = timeProvider.CreateTimer(OnTimer, null, delay, Timeout.InfiniteTimeSpan);
    }

    private void OnTimer(object? state)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            ScheduleNext();
        }
        Tick?.Invoke(this, Now);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _timer?.Dispose();
            _timer = null;
        }
    }
}
