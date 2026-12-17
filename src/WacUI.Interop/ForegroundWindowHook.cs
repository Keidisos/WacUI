using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;

namespace WacUI.Interop;

/// <summary>
/// Event-driven foreground tracking (SetWinEventHook EVENT_SYSTEM_FOREGROUND), no polling.
/// Create it on a thread with a message loop (the UI thread): callbacks arrive there.
/// WacUI's own windows are skipped, unless asked for.
/// </summary>
public sealed class ForegroundWindowHook : IDisposable
{
    private readonly WINEVENTPROC _callback; // kept alive while the hook exists
    private HWINEVENTHOOK _hook;

    /// <param name="ownProcess">Also report WacUI's own windows (a panel taking the keyboard).</param>
    public ForegroundWindowHook(bool ownProcess = false)
    {
        _callback = OnWinEvent;
        _hook = PInvoke.SetWinEventHook(
            PInvoke.EVENT_SYSTEM_FOREGROUND,
            PInvoke.EVENT_SYSTEM_FOREGROUND,
            HMODULE.Null,
            _callback,
            0,
            0,
            ownProcess ? PInvoke.WINEVENT_OUTOFCONTEXT : PInvoke.WINEVENT_OUTOFCONTEXT | PInvoke.WINEVENT_SKIPOWNPROCESS);
        if (_hook.IsNull)
        {
            throw new InvalidOperationException("SetWinEventHook(EVENT_SYSTEM_FOREGROUND) failed.");
        }
    }

    /// <summary>Raised with the new foreground window handle.</summary>
    public event Action<nint>? ForegroundChanged;

    private void OnWinEvent(HWINEVENTHOOK hook, uint @event, HWND hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (!hwnd.IsNull)
        {
            ForegroundChanged?.Invoke(hwnd);
        }
    }

    public void Dispose()
    {
        if (!_hook.IsNull)
        {
            PInvoke.UnhookWinEvent(_hook);
            _hook = default;
        }
    }
}
