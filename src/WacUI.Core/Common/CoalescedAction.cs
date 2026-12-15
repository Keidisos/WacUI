namespace WacUI.Core.Common;

/// <summary>
/// Runs an action on the thread pool, once, shortly after the first of a burst of requests.
/// System notifications (audio endpoints, network status) tend to arrive in bursts and must not
/// call back into the API that raised them from inside the callback.
/// </summary>
public sealed class CoalescedAction(Action action, TimeSpan delay)
{
    private int _queued;

    public void Request()
    {
        if (Interlocked.Exchange(ref _queued, 1) == 1)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            await Task.Delay(delay).ConfigureAwait(false);
            Volatile.Write(ref _queued, 0);
            action();
        });
    }
}
