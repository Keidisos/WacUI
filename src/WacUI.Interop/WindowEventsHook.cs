using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;

namespace WacUI.Interop;

/// <summary>What happened to a top-level window.</summary>
[Flags]
public enum WindowEventKind
{
    /// <summary>Created, destroyed, shown, hidden, cloaked or uncloaked.</summary>
    Structure = 1,

    /// <summary>Title changed.</summary>
    Name = 2,

    /// <summary>Minimised or restored.</summary>
    State = 4,

    /// <summary>Moved or resized (only with layout tracking).</summary>
    Layout = 8,
}

/// <summary>
/// Notifies when top-level windows appear, disappear, are renamed, minimised or (un)cloaked,
/// and optionally when they move or the mouse cursor moves, through SetWinEventHook (no
/// polling). Create it on a thread with a message loop (the UI thread). Events are raw and
/// may come in bursts: coalesce before doing real work.
/// </summary>
public sealed class WindowEventsHook : IDisposable
{
    private const int OBJID_WINDOW = 0;
    private const int OBJID_CURSOR = -9;
    private const int CHILDID_SELF = 0;

    private readonly WINEVENTPROC _callback; // kept alive while the hooks exist
    private readonly List<HWINEVENTHOOK> _hooks = [];

    // The hooks that depend on layout tracking (replaced when it is turned on or off).
    private readonly List<HWINEVENTHOOK> _layoutHooks = [];

    /// <param name="trackLayout">
    /// Also report window moves/resizes and cursor moves (EVENT_OBJECT_LOCATIONCHANGE). That
    /// event fires on every mouse move: only ask for it when something needs it (auto-hide).
    /// </param>
    public WindowEventsHook(bool trackLayout)
    {
        TracksLayout = trackLayout;
        _callback = OnWinEvent;
        Add(PInvoke.EVENT_OBJECT_CREATE, PInvoke.EVENT_OBJECT_HIDE);
        Add(PInvoke.EVENT_OBJECT_CLOAKED, PInvoke.EVENT_OBJECT_UNCLOAKED);
        Add(PInvoke.EVENT_SYSTEM_MINIMIZESTART, PInvoke.EVENT_SYSTEM_MINIMIZEEND);
        AddLayoutHooks();
    }

    public bool TracksLayout { get; private set; }

    /// <summary>Turns layout tracking on or off (a bar switched to or from overlap mode). UI thread.</summary>
    public void SetTrackLayout(bool trackLayout)
    {
        if (trackLayout == TracksLayout)
        {
            return;
        }

        foreach (var hook in _layoutHooks)
        {
            PInvoke.UnhookWinEvent(hook);
            _hooks.Remove(hook);
        }

        _layoutHooks.Clear();
        TracksLayout = trackLayout;
        AddLayoutHooks();
    }

    private void AddLayoutHooks()
    {
        if (TracksLayout)
        {
            // LOCATIONCHANGE (0x800B) and NAMECHANGE (0x800C) are adjacent: one hook.
            _layoutHooks.Add(Add(PInvoke.EVENT_OBJECT_LOCATIONCHANGE, PInvoke.EVENT_OBJECT_NAMECHANGE));
            _layoutHooks.Add(Add(PInvoke.EVENT_SYSTEM_MOVESIZEEND, PInvoke.EVENT_SYSTEM_MOVESIZEEND));
        }
        else
        {
            _layoutHooks.Add(Add(PInvoke.EVENT_OBJECT_NAMECHANGE, PInvoke.EVENT_OBJECT_NAMECHANGE));
        }
    }

    /// <summary>A top-level window may have changed (handle given; it may already be destroyed).</summary>
    public event Action<nint, WindowEventKind>? WindowChanged;

    /// <summary>The mouse cursor moved (only with layout tracking). Read its position with <see cref="WindowInfo.GetCursorPosition"/>.</summary>
    public event Action? CursorMoved;

    /// <summary>A window (top-level or not) was uncloaked: shown by the shell (toasts, flyouts, virtual desktops).</summary>
    public event Action<nint>? Uncloaked;

    private HWINEVENTHOOK Add(uint min, uint max)
    {
        var hook = PInvoke.SetWinEventHook(min, max, HMODULE.Null, _callback, 0, 0,
            PInvoke.WINEVENT_OUTOFCONTEXT | PInvoke.WINEVENT_SKIPOWNPROCESS);
        if (hook.IsNull)
        {
            throw new InvalidOperationException($"SetWinEventHook(0x{min:X}-0x{max:X}) failed.");
        }

        _hooks.Add(hook);
        return hook;
    }

    private void OnWinEvent(HWINEVENTHOOK hook, uint @event, HWND hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject == OBJID_CURSOR)
        {
            if (@event == PInvoke.EVENT_OBJECT_LOCATIONCHANGE)
            {
                CursorMoved?.Invoke();
            }

            return;
        }

        if (hwnd.IsNull || idObject != OBJID_WINDOW || idChild != CHILDID_SELF)
        {
            return;
        }

        if (@event == PInvoke.EVENT_OBJECT_UNCLOAKED)
        {
            Uncloaked?.Invoke(hwnd);
        }

        var kind = @event switch
        {
            PInvoke.EVENT_OBJECT_LOCATIONCHANGE or PInvoke.EVENT_SYSTEM_MOVESIZEEND => WindowEventKind.Layout,
            PInvoke.EVENT_OBJECT_NAMECHANGE => WindowEventKind.Name,
            PInvoke.EVENT_SYSTEM_MINIMIZESTART or PInvoke.EVENT_SYSTEM_MINIMIZEEND => WindowEventKind.State,
            _ => WindowEventKind.Structure,
        };

        // A destroyed window can no longer be checked: let the listener compare with what it knows.
        if (@event == PInvoke.EVENT_OBJECT_DESTROY || TopLevelWindows.IsTopLevel(hwnd))
        {
            WindowChanged?.Invoke(hwnd, kind);
        }
    }

    public void Dispose()
    {
        foreach (var hook in _hooks)
        {
            PInvoke.UnhookWinEvent(hook);
        }

        _hooks.Clear();
        _layoutHooks.Clear();
    }
}
