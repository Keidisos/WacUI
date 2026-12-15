namespace WacUI.Core.Lifetime;

/// <summary>
/// Listens on a named event so external tools (tools/run-dev.ps1 -Stop) can ask
/// WacUI to exit cleanly, which lets it restore the Windows taskbar itself.
/// </summary>
public sealed class ShutdownSignal : IDisposable
{
    private readonly EventWaitHandle _event;
    private readonly object _gate = new();
    private RegisteredWaitHandle? _registration;
    private bool _disposed;

    public ShutdownSignal(string eventName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventName);
        EventName = eventName;
        _event = new EventWaitHandle(false, EventResetMode.AutoReset, eventName);
        // Ignore a stale signal left over from a previous run.
        _event.Reset();
    }

    public string EventName { get; }

    /// <summary>Raised once, on a thread-pool thread, when the event is signalled.</summary>
    public event EventHandler? Requested;

    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _registration ??= ThreadPool.RegisterWaitForSingleObject(
                _event,
                (_, timedOut) =>
                {
                    if (!timedOut)
                    {
                        Requested?.Invoke(this, EventArgs.Empty);
                    }
                },
                state: null,
                Timeout.Infinite,
                executeOnlyOnce: true);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _registration?.Unregister(null);
            _event.Dispose();
        }
    }
}
