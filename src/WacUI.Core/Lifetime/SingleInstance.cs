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
