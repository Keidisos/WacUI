using System.ComponentModel;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.DataExchange;
using Windows.Win32.UI.WindowsAndMessaging;

namespace WacUI.Interop;

/// <summary>Receives one Shell_NotifyIcon call (a SHELLTRAYDATA block). Returns false if it was not taken.</summary>
public delegate bool TrayDataHandler(ReadOnlySpan<byte> data);

/// <summary>What an application told its taskbar button through ITaskbarList3.</summary>
public enum TaskbarListKind
{
    /// <summary>SetProgressValue: <see cref="TaskbarListMessage.Value"/> is the progress, 0 to <see cref="TaskbarListMessage.ProgressMax"/>.</summary>
    ProgressValue,

    /// <summary>SetProgressState: <see cref="TaskbarListMessage.Value"/> is a TBPFLAG.</summary>
    ProgressState,

    /// <summary>SetOverlayIcon: <see cref="TaskbarListMessage.Value"/> is a copy of the icon (0: removed), which the receiver destroys.</summary>
    OverlayIcon,
}

/// <param name="Window">The window whose taskbar button it is.</param>
public readonly record struct TaskbarListMessage(TaskbarListKind Kind, nint Window, nint Value)
{
    /// <summary>The progress values sent by ITaskbarList3 are scaled to 0..65535.</summary>
    public const int ProgressMax = 0xFFFF;
}

/// <summary>
/// Hosts the notification area, the way alternative taskbars do (undocumented): a hidden
/// window of class Shell_TrayWnd placed above Explorer's, so Shell_NotifyIcon, which sends its
/// data to the first Shell_TrayWnd it finds, reaches WacUI first. Every message is then
/// passed on to Explorer's taskbar, which therefore keeps all its icons: when WacUI stops (or
/// crashes), its window disappears and Explorer simply receives the messages again.
/// The window runs on its own thread, so a busy UI never delays the applications.
/// <para>
/// The same goes for taskbar buttons (undocumented too, as alternative taskbars do): an
/// application's ITaskbarList3 sends its calls to the window named by the TaskbandHWND property
/// of the first Shell_TrayWnd. WacUI's window names a small window of its own, which reads the
/// progress and overlay icons and passes every call on to Explorer's taskband. Explorer's
/// windows are never changed.
/// </para>
/// </summary>
public sealed unsafe class NotifyAreaHost : IDisposable
{
    public const string WindowClass = "Shell_TrayWnd";

    private const string TaskbandClass = "WacUI.Taskband";
    private const string TaskbandProperty = "TaskbandHWND";

    // ITaskbarList3 messages (WM_USER + n) sent to the taskband.
    private const uint FirstTaskbandMessage = 50;
    private const uint LastTaskbandMessage = 90;
    private const uint SetProgressValueMessage = 64;
    private const uint SetProgressStateMessage = 65;
    private const uint SetOverlayIconMessage = 79;

    // Marks WacUI's window so that the taskbar code (and a second WacUI) never takes it for Explorer's.
    private const string MarkerProperty = "WacUI.NotifyAreaHost";

    private const uint WM_DESTROY = 0x0002;
    private const uint WM_CLOSE = 0x0010;
    private const uint WM_COMMAND = 0x0111;
    private const uint WM_TIMER = 0x0113;
    private const uint WM_USER = 0x0400;
    private const uint WM_APP = 0x8000;

    // dwData of WM_COPYDATA: 1 = Shell_NotifyIcon, 3 = Shell_NotifyIconGetRect.
    private const nuint IconRectData = 3;
    private const int IconRectSignature = 0x34753423;

    private const nuint CheckTimer = 1;
    private const nuint ExplorerRestartTimer = 2;
    private const uint CheckIntervalMs = 2000;
    private const uint ExplorerRestartDelayMs = 1000;
    private const uint ForwardTimeoutMs = 4000;

    private static readonly HWND HwndTopmost = new(-1);
    private static readonly HWND HwndMessage = new(-3);
    private static readonly WNDPROC s_wndProc = StaticWndProc;
    private static NotifyAreaHost? s_instance;

    private readonly TrayDataHandler _onTrayData;
    private readonly Action<string, Exception?> _log;
    private readonly Action<TaskbarListMessage>? _onTaskbarList;
    private readonly object _anchorGate = new();
    private PixelRect? _iconAnchor;
    private Thread? _thread;
    private HWND _hwnd;
    private HWND _taskband;
    private bool _onTop = true;

    /// <param name="onTrayData">Called on the host thread for every Shell_NotifyIcon call.</param>
    /// <param name="log">Diagnostics, called on the host thread.</param>
    /// <param name="onTaskbarList">Called on the host thread for taskbar button progress and overlay icons; null: not read.</param>
    public NotifyAreaHost(TrayDataHandler onTrayData, Action<string, Exception?> log, Action<TaskbarListMessage>? onTaskbarList = null)
    {
        _onTrayData = onTrayData;
        _log = log;
        _onTaskbarList = onTaskbarList;
    }

    /// <summary>Every 2 seconds, on the host thread.</summary>
    public event Action? Tick;

    /// <summary>
    /// The applications may have sent their icons to Explorer only (Explorer restarted, or
    /// its taskbar went above WacUI's window for a moment): ask them again. Host thread.
    /// </summary>
    public event Action<string>? IconsLost;

    public nint Handle => _hwnd;

    /// <summary>
    /// Screen rectangle (physical pixels) returned to applications that ask where their icon
    /// is (Shell_NotifyIconGetRect), to place their own pop-ups. Null: Explorer answers.
    /// </summary>
    public PixelRect? IconAnchor
    {
        get { lock (_anchorGate) { return _iconAnchor; } }
        set { lock (_anchorGate) { _iconAnchor = value; } }
    }

    /// <summary>
    /// Creates the window, above Explorer's taskbar. <paramref name="bounds"/>: the rectangle
    /// applications see as the taskbar's (some place their windows next to it). Throws if the
    /// window cannot be created.
    /// </summary>
    public void Start(PixelRect bounds)
    {
        if (Interlocked.CompareExchange(ref s_instance, this, null) is not null)
        {
            throw new InvalidOperationException("The notification area is already hosted.");
        }

        using var ready = new ManualResetEventSlim();
        Exception? error = null;
        _thread = new Thread(() => Run(bounds, ready, e => error = e))
        {
            IsBackground = true,
            Name = "WacUI notification area",
        };
        _thread.Start();
        if (!ready.Wait(TimeSpan.FromSeconds(5)) || error is not null)
        {
            Interlocked.CompareExchange(ref s_instance, null, this);
            throw new InvalidOperationException("Could not create the notification area window.", error);
        }
    }

    /// <summary>Moves the window (the rectangle applications see as the taskbar's). Any thread.</summary>
    public void SetBounds(PixelRect bounds)
    {
        if (!_hwnd.IsNull)
        {
            PInvoke.SetWindowPos(_hwnd, HwndTopmost, bounds.Left, bounds.Top, bounds.Width, bounds.Height,
                SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_ASYNCWINDOWPOS);
        }
    }

    /// <summary>
    /// Sends TaskbarCreated to every other application's windows, like Explorer after a
    /// restart: they add their icons again, this time through WacUI. Any thread.
    /// </summary>
    public static int AskApplicationsForIcons()
    {
        var handles = new List<HWND>();
        var gc = GCHandle.Alloc(handles);
        try
        {
            PInvoke.EnumWindows(s_collect, (nint)gc);
        }
        finally
        {
            gc.Free();
        }

        var ownPid = (uint)Environment.ProcessId;
        var message = TaskbarWindows.TaskbarCreatedMessage;
        var sent = 0;
        foreach (var hwnd in handles)
        {
            if (WindowInfo.GetProcessId(hwnd) == ownPid || TaskbarWindows.IsTaskbarClass(WindowInfo.GetClassName(hwnd)))
            {
                continue;
            }

            if (PInvoke.PostMessage(hwnd, message, 0, 0))
            {
                sent++;
            }
        }

        return sent;
    }

    /// <summary>
    /// Posts a mouse or keyboard notification to an icon's window, as Explorer does:
    /// NOTIFYICON_VERSION_4 gets the anchor point in wParam and (event, id) in lParam, older
    /// versions get the id in wParam and the event in lParam. The application is allowed to
    /// take the foreground (to show its menu or window). Any thread.
    /// </summary>
    public static bool PostIconMessage(nint hwnd, uint callbackMessage, uint id, uint version, uint message, int x, int y)
    {
        var target = new HWND(hwnd);
        if (callbackMessage == 0 || !PInvoke.IsWindow(target))
        {
            return false;
        }

        PInvoke.AllowSetForegroundWindow(WindowInfo.GetProcessId(hwnd));
        WPARAM wParam;
        LPARAM lParam;
        if (version >= 4)
        {
            wParam = (nuint)(uint)(((ushort)x) | ((ushort)y << 16));
            lParam = (nint)(int)((message & 0xFFFF) | ((id & 0xFFFF) << 16));
        }
        else
        {
            wParam = id;
            lParam = (nint)message;
        }

        return PInvoke.PostMessage(target, callbackMessage, wParam, lParam);
    }

    /// <summary>True if <paramref name="hwnd"/> is a notification-area window of WacUI (this process or another).</summary>
    public static bool IsHostWindow(nint hwnd)
    {
        fixed (char* name = MarkerProperty)
        {
            return !PInvoke.GetProp(new HWND(hwnd), name).IsNull;
        }
    }

    /// <summary>Explorer's taskbar window (Shell_TrayWnd that is not WacUI's), or 0.</summary>
    public static nint FindExplorerTray()
    {
        HWND after = HWND.Null;
        while (true)
        {
            after = PInvoke.FindWindowEx(HWND.Null, after, WindowClass, null);
            if (after.IsNull || !IsHostWindow(after))
            {
                return after;
            }
        }
    }

    /// <summary>Copies an icon handle (applications may destroy theirs as soon as the call returns).</summary>
    public static nint CopyIcon(nint icon) => icon == 0 ? 0 : (nint)PInvoke.CopyIcon(new HICON(icon)).Value;

    public static void DestroyIcon(nint icon)
    {
        if (icon != 0)
        {
            PInvoke.DestroyIcon(new HICON(icon));
        }
    }

    public static bool IsWindow(nint hwnd) => PInvoke.IsWindow(new HWND(hwnd));

    public void Dispose()
    {
        if (!_hwnd.IsNull)
        {
            PInvoke.PostMessage(_hwnd, WM_CLOSE, 0, 0);
            _thread?.Join(TimeSpan.FromSeconds(2));
        }

        Interlocked.CompareExchange(ref s_instance, null, this);
    }

    private void Run(PixelRect bounds, ManualResetEventSlim ready, Action<Exception> fail)
    {
        var module = PInvoke.GetModuleHandle((PCWSTR)null);
        var instance = new HINSTANCE(module.Value);
        fixed (char* className = WindowClass)
        fixed (char* title = string.Empty)
        fixed (char* marker = MarkerProperty)
        {
            try
            {
                var windowClass = new WNDCLASSEXW
                {
                    cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                    lpfnWndProc = s_wndProc,
                    hInstance = instance,
                    lpszClassName = className,
                };
                if (PInvoke.RegisterClassEx(in windowClass) == 0)
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "RegisterClassEx failed");
                }

                // Never shown: only its class, position in the Z order and rectangle matter.
                var hwnd = PInvoke.CreateWindowEx(
                    WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_TOPMOST | WINDOW_EX_STYLE.WS_EX_NOACTIVATE,
                    className, title, WINDOW_STYLE.WS_POPUP,
                    bounds.Left, bounds.Top, bounds.Width, bounds.Height,
                    HWND.Null, HMENU.Null, instance, null);
                if (hwnd.IsNull)
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateWindowEx failed");
                }

                _hwnd = hwnd;
                PInvoke.SetProp(hwnd, marker, new HANDLE(1));
                // Applications running at a lower integrity level may still send their icons.
                PInvoke.ChangeWindowMessageFilterEx(hwnd, PInvoke.WM_COPYDATA, WINDOW_MESSAGE_FILTER_ACTION.MSGFLT_ALLOW);
                PInvoke.ChangeWindowMessageFilterEx(hwnd, TaskbarWindows.TaskbarCreatedMessage, WINDOW_MESSAGE_FILTER_ACTION.MSGFLT_ALLOW);
                if (_onTaskbarList is not null)
                {
                    CreateTaskband(instance);
                }

                BringToTop();
                PInvoke.SetTimer(hwnd, CheckTimer, CheckIntervalMs, null);
            }
            catch (Exception ex)
            {
                fail(ex);
                ready.Set();
                PInvoke.UnregisterClass(className, instance);
                return;
            }

            ready.Set();
            while (PInvoke.GetMessage(out var msg, HWND.Null, 0, 0).Value > 0)
            {
                PInvoke.TranslateMessage(in msg);
                PInvoke.DispatchMessage(in msg);
            }

            _hwnd = HWND.Null;
            PInvoke.UnregisterClass(className, instance);
            fixed (char* taskbandClass = TaskbandClass)
            {
                PInvoke.UnregisterClass(taskbandClass, instance);
            }
        }
    }

    /// <summary>
    /// The window that receives the applications' ITaskbarList3 calls (message-only, same thread),
    /// named by the TaskbandHWND property of WacUI's Shell_TrayWnd. Without it, they reach Explorer.
    /// </summary>
    private void CreateTaskband(HINSTANCE instance)
    {
        fixed (char* className = TaskbandClass)
        fixed (char* title = string.Empty)
        fixed (char* property = TaskbandProperty)
        {
            var windowClass = new WNDCLASSEXW
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                lpfnWndProc = s_wndProc,
                hInstance = instance,
                lpszClassName = className,
            };
            if (PInvoke.RegisterClassEx(in windowClass) == 0)
            {
                _log("Taskbar buttons: RegisterClassEx failed, progress and overlay icons not read", new Win32Exception(Marshal.GetLastWin32Error()));
                return;
            }

            var taskband = PInvoke.CreateWindowEx(0, className, title, 0, 0, 0, 0, 0, HwndMessage, HMENU.Null, instance, null);
            if (taskband.IsNull)
            {
                _log("Taskbar buttons: CreateWindowEx failed, progress and overlay icons not read", new Win32Exception(Marshal.GetLastWin32Error()));
                return;
            }

            _taskband = taskband;
            for (var n = FirstTaskbandMessage; n <= LastTaskbandMessage; n++)
            {
                PInvoke.ChangeWindowMessageFilterEx(taskband, WM_USER + n, WINDOW_MESSAGE_FILTER_ACTION.MSGFLT_ALLOW);
            }

            PInvoke.SetProp(_hwnd, property, new HANDLE(taskband.Value));
        }
    }

    /// <summary>Explorer's taskband (the TaskbandHWND of its Shell_TrayWnd), or null.</summary>
    private static HWND FindExplorerTaskband()
    {
        var explorer = new HWND(FindExplorerTray());
        if (explorer.IsNull)
        {
            return HWND.Null;
        }

        fixed (char* property = TaskbandProperty)
        {
            return new HWND(PInvoke.GetProp(explorer, property).Value);
        }
    }

    private LRESULT TaskbandProc(HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam)
    {
        if (msg is < WM_USER or >= WM_APP)
        {
            return PInvoke.DefWindowProc(hwnd, msg, wParam, lParam);
        }

        // Explorer's taskbar gets every call too, so it is up to date when WacUI stops. The
        // overlay icon is still valid: the application waits for this call to return.
        var result = new LRESULT(0);
        var explorer = FindExplorerTaskband();
        if (!explorer.IsNull && PInvoke.SendMessageTimeout(explorer, msg, wParam, lParam,
                SEND_MESSAGE_TIMEOUT_FLAGS.SMTO_ABORTIFHUNG, ForwardTimeoutMs, out var answer).Value != 0)
        {
            result = new LRESULT((nint)answer);
        }

        var window = (nint)wParam.Value;
        switch (msg - WM_USER)
        {
            case SetProgressValueMessage:
                _onTaskbarList!(new TaskbarListMessage(TaskbarListKind.ProgressValue, window, lParam.Value));
                break;
            case SetProgressStateMessage:
                _onTaskbarList!(new TaskbarListMessage(TaskbarListKind.ProgressState, window, lParam.Value));
                break;
            case SetOverlayIconMessage:
                _onTaskbarList!(new TaskbarListMessage(TaskbarListKind.OverlayIcon, window, CopyIcon(lParam.Value)));
                break;
        }

        return result;
    }

    private static LRESULT StaticWndProc(HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam)
    {
        var host = s_instance;
        if (host is null || (hwnd != host._hwnd && hwnd != host._taskband))
        {
            // Messages sent while the window is being created, before _hwnd is known.
            return PInvoke.DefWindowProc(hwnd, msg, wParam, lParam);
        }

        try
        {
            return hwnd == host._taskband
                ? host.TaskbandProc(hwnd, msg, wParam, lParam)
                : host.WndProc(hwnd, msg, wParam, lParam);
        }
        catch (Exception ex)
        {
            // Never let an exception cross into native code (the sending application waits on us).
            host._log("Notification area: message handling failed", ex);
            return new LRESULT(0);
        }
    }

    private LRESULT WndProc(HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam)
    {
        switch (msg)
        {
            case PInvoke.WM_COPYDATA:
                return new LRESULT(OnCopyData(wParam, lParam));
            case WM_TIMER when wParam.Value == CheckTimer:
                CheckTopPosition();
                Tick?.Invoke();
                return new LRESULT(0);
            case WM_TIMER when wParam.Value == ExplorerRestartTimer:
                PInvoke.KillTimer(hwnd, ExplorerRestartTimer);
                BringToTop();
                IconsLost?.Invoke("Explorer restarted");
                return new LRESULT(0);
            case WM_CLOSE:
                PInvoke.DestroyWindow(hwnd);
                return new LRESULT(0);
            case WM_DESTROY:
                PInvoke.KillTimer(hwnd, CheckTimer);
                fixed (char* marker = MarkerProperty)
                fixed (char* taskband = TaskbandProperty)
                {
                    PInvoke.RemoveProp(hwnd, marker);
                    PInvoke.RemoveProp(hwnd, taskband);
                }

                if (!_taskband.IsNull)
                {
                    var window = _taskband;
                    _taskband = HWND.Null;
                    PInvoke.DestroyWindow(window);
                }

                PInvoke.PostQuitMessage(0);
                return new LRESULT(0);
            case WM_COMMAND:
                // Commands meant for the taskbar (show desktop, cascade...).
                return new LRESULT(Forward(msg, wParam, lParam));
        }

        if (msg == TaskbarWindows.TaskbarCreatedMessage)
        {
            // Explorer's new taskbar is above WacUI's window and receives the icons first: let
            // it settle, take the top position back, then ask the applications again.
            PInvoke.SetTimer(hwnd, ExplorerRestartTimer, ExplorerRestartDelayMs, null);
            return new LRESULT(0);
        }

        if (msg is >= WM_USER and < WM_APP)
        {
            // Private taskbar messages: Explorer's business.
            return new LRESULT(Forward(msg, wParam, lParam));
        }

        return PInvoke.DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private nint OnCopyData(WPARAM wParam, LPARAM lParam)
    {
        var data = (COPYDATASTRUCT*)lParam.Value;
        if (data is null || data->lpData is null)
        {
            return Forward(PInvoke.WM_COPYDATA, wParam, lParam);
        }

        var bytes = new ReadOnlySpan<byte>(data->lpData, (int)data->cbData);
        if (data->dwData == 1)
        {
            var taken = _onTrayData(bytes);
            // Explorer gets every icon too, so it has them all when WacUI stops.
            var explorer = Forward(PInvoke.WM_COPYDATA, wParam, lParam);
            return taken ? 1 : explorer;
        }

        if (data->dwData == IconRectData && IconAnchor is { } anchor && bytes.Length >= 8
            && MemoryMarshal.Read<int>(bytes) == IconRectSignature)
        {
            // Shell_NotifyIconGetRect asks for the top-left (1) then the bottom-right (2) corner.
            switch (MemoryMarshal.Read<int>(bytes[4..]))
            {
                case 1:
                    return MakeLong(anchor.Left, anchor.Top);
                case 2:
                    return MakeLong(anchor.Right, anchor.Bottom);
            }
        }

        // AppBar messages (dwData 0, including WacUI's own bars) and anything else: Explorer.
        return Forward(PInvoke.WM_COPYDATA, wParam, lParam);
    }

    private nint Forward(uint msg, WPARAM wParam, LPARAM lParam)
    {
        var explorer = new HWND(FindExplorerTray());
        if (explorer.IsNull)
        {
            return 0;
        }

        // WM_COPYDATA is copied again into Explorer by the system. While waiting, this thread
        // still handles messages sent to it, so Explorer calling back cannot deadlock.
        var sent = PInvoke.SendMessageTimeout(explorer, msg, wParam, lParam,
            SEND_MESSAGE_TIMEOUT_FLAGS.SMTO_ABORTIFHUNG, ForwardTimeoutMs, out var result);
        return sent.Value == 0 ? 0 : (nint)result;
    }

    // Explorer raises its taskbar to the top of the Z order now and then: take the place back.
    private void CheckTopPosition()
    {
        if (PInvoke.FindWindow(WindowClass, null) == _hwnd)
        {
            _onTop = true;
            return;
        }

        BringToTop();
        var back = PInvoke.FindWindow(WindowClass, null) == _hwnd;
        if (_onTop || back)
        {
            _log(back ? "Notification area: Explorer's taskbar went above WacUI's window, place taken back"
                      : "Notification area: cannot get above Explorer's taskbar window", null);
        }

        _onTop = back;
        if (back)
        {
            IconsLost?.Invoke("Explorer's taskbar was above WacUI");
        }
    }

    private void BringToTop() =>
        PInvoke.SetWindowPos(_hwnd, HwndTopmost, 0, 0, 0, 0,
            SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);

    private static nint MakeLong(int low, int high) => (nint)(int)((ushort)low | ((uint)(ushort)high << 16));

    private static readonly WNDENUMPROC s_collect = Collect;

    private static BOOL Collect(HWND hwnd, LPARAM lParam)
    {
        ((List<HWND>)GCHandle.FromIntPtr(lParam).Target!).Add(hwnd);
        return true;
    }
}
