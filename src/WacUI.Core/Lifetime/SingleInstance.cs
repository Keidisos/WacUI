namespace WacUI.Core.Lifetime;

/// <summary>
/// Named-mutex guard: only the first instance in the session owns it.
/// Must be disposed on the thread that created it (the mutex is thread-affine).
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private bool _owned;

    public SingleInstance(string mutexName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mutexName);
        _mutex = new Mutex(initiallyOwned: true, mutexName, out _owned);
    }

    /// <summary>
    /// Waits up to <paramref name="wait"/> for the running instance to exit (WacUI restarting
    /// itself: the new process starts before the old one is gone).
    /// </summary>
    public SingleInstance(string mutexName, TimeSpan wait)
        : this(mutexName)
    {
        if (_owned || wait <= TimeSpan.Zero)
        {
            return;
        }

        try
        {
            _owned = _mutex.WaitOne(wait);
        }
        catch (AbandonedMutexException)
        {
            // The previous instance died without releasing it: the mutex is ours now.
            _owned = true;
        }
    }

    public bool IsFirstInstance => _owned;

    public void Dispose()
    {
        if (_owned)
        {
            _mutex.ReleaseMutex();
            _owned = false;
        }
        _mutex.Dispose();
    }
}
