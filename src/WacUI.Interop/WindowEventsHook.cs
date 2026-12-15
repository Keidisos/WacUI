using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;

namespace WacUI.Interop;

/// <summary>
/// Notifies when top-level windows appear, disappear, are renamed or (un)cloaked, through
/// SetWinEventHook (no polling). Create it on a thread with a message loop (the UI thread).
/// Events are raw and may come in bursts: coalesce before re-enumerating.
/// </summary>
public sealed class WindowEventsHook : IDisposable
{
    private const int OBJID_WINDOW = 0;
    private const int CHILDID_SELF = 0;

    private readonly WINEVENTPROC _callback; // kept alive while the hooks exist
    private readonly List<HWINEVENTHOOK> _hooks = [];

    public WindowEventsHook()
    {
        _callback = OnWinEvent;
        // Narrow ranges on purpose: EVENT_OBJECT_LOCATIONCHANGE (inside the full range)
        // fires on every mouse move and would wake WacUI constantly.
        Add(PInvoke.EVENT_OBJECT_CREATE, PInvoke.EVENT_OBJECT_HIDE);
        Add(PInvoke.EVENT_OBJECT_NAMECHANGE, PInvoke.EVENT_OBJECT_NAMECHANGE);
        Add(PInvoke.EVENT_OBJECT_CLOAKED, PInvoke.EVENT_OBJECT_UNCLOAKED);
    }

    /// <summary>A top-level window may have changed (handle given; it may already be destroyed).</summary>
    public event Action<nint>? WindowChanged;

    private void Add(uint min, uint max)
    {
        var hook = PInvoke.SetWinEventHook(min, max, HMODULE.Null, _callback, 0, 0,
            PInvoke.WINEVENT_OUTOFCONTEXT | PInvoke.WINEVENT_SKIPOWNPROCESS);
        if (hook.IsNull)
        {
            throw new InvalidOperationException($"SetWinEventHook(0x{min:X}-0x{max:X}) failed.");
        }

        _hooks.Add(hook);
    }

    private void OnWinEvent(HWINEVENTHOOK hook, uint @event, HWND hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd.IsNull || idObject != OBJID_WINDOW || idChild != CHILDID_SELF)
        {
            return;
        }

        // A destroyed window can no longer be checked: let the listener compare with what it knows.
        if (@event == PInvoke.EVENT_OBJECT_DESTROY || TopLevelWindows.IsTopLevel(hwnd))
        {
            WindowChanged?.Invoke(hwnd);
        }
    }

    public void Dispose()
    {
        foreach (var hook in _hooks)
        {
            PInvoke.UnhookWinEvent(hook);
        }

        _hooks.Clear();
    }
}
