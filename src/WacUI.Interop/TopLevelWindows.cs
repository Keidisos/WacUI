using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.System.Com.StructuredStorage;
using Windows.Win32.UI.Shell.PropertiesSystem;
using Windows.Win32.UI.WindowsAndMessaging;

namespace WacUI.Interop;

/// <summary>An application window as the taskbar would show it.</summary>
/// <param name="AppUserModelId">Explicit AppUserModelID of the window (Store apps, many modern apps), or null.</param>
public sealed record TopLevelWindow(
    nint Handle,
    string Title,
    uint ProcessId,
    string? ProcessPath,
    string? AppUserModelId,
    bool IsMinimized);

/// <summary>Enumerates and drives other applications' top-level windows.</summary>
public static unsafe class TopLevelWindows
{
    private static readonly HashSet<string> IgnoredClasses = new(StringComparer.Ordinal)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
    };

    /// <summary>
    /// Windows that belong in a dock/taskbar, topmost first (Z order): visible, not cloaked
    /// (suspended Store apps, other virtual desktops), with a title, not tool windows, and
    /// either unowned or explicitly marked as app windows. WacUI's own windows are excluded.
    /// </summary>
    public static IReadOnlyList<TopLevelWindow> Enumerate()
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
        var result = new List<TopLevelWindow>(handles.Count);
        var known = Volatile.Read(ref s_processes);
        var processes = new Dictionary<uint, ProcessInfo>();
        foreach (var hwnd in handles)
        {
            if (!IsAppWindow(hwnd))
            {
                continue;
            }

            var pid = WindowInfo.GetProcessId(hwnd);
            if (pid == ownPid)
            {
                continue;
            }

            if (!processes.TryGetValue(pid, out var process))
            {
                // Opening the process twice per enumeration was most of its cost: reuse what the
                // last enumeration read.
                if (!known.TryGetValue(pid, out process))
                {
                    process = new ProcessInfo(WindowInfo.GetProcessPath(pid), GetPackagedAppUserModelId(pid));
                }

                processes[pid] = process;
            }

            result.Add(new TopLevelWindow(
                hwnd,
                WindowInfo.GetTitle(hwnd),
                pid,
                process.Path,
                GetAppUserModelId(hwnd) ?? process.Aumid,
                PInvoke.IsIconic(hwnd)));
        }

        // Only the processes that still have windows are kept: one that exits drops out at the
        // next enumeration (its windows' destruction asks for one), so a reused id is read afresh.
        Volatile.Write(ref s_processes, processes);
        return result;
    }

    private sealed record ProcessInfo(string? Path, string? Aumid);

    /// <summary>Process path and AppUserModelID by process id, from the last enumeration.</summary>
    private static Dictionary<uint, ProcessInfo> s_processes = [];

    /// <summary>
    /// Screen bounds (physical pixels, visible frame without the invisible resize borders) of
    /// the application windows that are on screen: the ones <see cref="Enumerate"/> lists,
    /// minus minimised ones. WacUI's own windows are excluded.
    /// </summary>
    public static IReadOnlyList<PixelRect> GetVisibleAppWindowBounds()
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
        var result = new List<PixelRect>();
        foreach (var hwnd in handles)
        {
            if (PInvoke.IsIconic(hwnd) || !IsAppWindow(hwnd) || WindowInfo.GetProcessId(hwnd) == ownPid)
            {
                continue;
            }

            if (GetFrameBounds(hwnd) is { IsEmpty: false } bounds)
            {
                result.Add(bounds);
            }
        }

        return result;
    }

    private static PixelRect? GetFrameBounds(HWND hwnd)
    {
        RECT rc;
        if (PInvoke.DwmGetWindowAttribute(hwnd, DWMWINDOWATTRIBUTE.DWMWA_EXTENDED_FRAME_BOUNDS, &rc, (uint)sizeof(RECT)).Failed
            && !PInvoke.GetWindowRect(hwnd, out rc))
        {
            return null;
        }

        return new PixelRect(rc.left, rc.top, rc.right, rc.bottom);
    }

    /// <summary>True if <paramref name="hwnd"/> is a top-level window (not a child control).</summary>
    public static bool IsTopLevel(nint hwnd) =>
        PInvoke.GetAncestor(new HWND(hwnd), GET_ANCESTOR_FLAGS.GA_ROOT) == new HWND(hwnd);

    public static bool Exists(nint hwnd) => PInvoke.IsWindow(new HWND(hwnd));

    public static bool IsVisible(nint hwnd) => PInvoke.IsWindowVisible(new HWND(hwnd));

    public static bool IsMinimized(nint hwnd) => PInvoke.IsIconic(new HWND(hwnd));

    /// <summary>Restores the window if minimised and brings it to the foreground.</summary>
    public static bool Activate(nint hwnd)
    {
        var h = new HWND(hwnd);
        if (PInvoke.IsIconic(h))
        {
            PInvoke.ShowWindow(h, SHOW_WINDOW_CMD.SW_RESTORE);
        }

        return PInvoke.SetForegroundWindow(h);
    }

    public static void Minimize(nint hwnd) =>
        PInvoke.ShowWindow(new HWND(hwnd), SHOW_WINDOW_CMD.SW_MINIMIZE);

    /// <summary>
    /// The process that runs the app behind a window. A Store app's frame belongs to
    /// ApplicationFrameHost, shared by every such app: the app's own process is the one that
    /// owns the content window hosted in the frame. 0 if the window is gone.
    /// </summary>
    public static uint GetAppProcessId(nint hwnd)
    {
        var pid = WindowInfo.GetProcessId(hwnd);
        if (pid == 0 || !string.Equals(Path.GetFileName(WindowInfo.GetProcessPath(pid)), "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
        {
            return pid;
        }

        var children = new List<HWND>();
        var gc = GCHandle.Alloc(children);
        try
        {
            PInvoke.EnumChildWindows(new HWND(hwnd), s_collect, (nint)gc);
        }
        finally
        {
            gc.Free();
        }

        foreach (var child in children)
        {
            var childPid = WindowInfo.GetProcessId(child);
            if (childPid != 0 && childPid != pid)
            {
                return childPid;
            }
        }

        return pid; // suspended or still starting: only the host is known
    }

    /// <summary>Asks the window to close (WM_CLOSE): the app may still ask to save its work.</summary>
    public static void Close(nint hwnd) =>
        PInvoke.PostMessage(new HWND(hwnd), PInvoke.WM_CLOSE, default, default);

    private static bool IsAppWindow(HWND hwnd)
    {
        if (!PInvoke.IsWindowVisible(hwnd) || IsCloaked(hwnd))
        {
            return false;
        }

        var exStyle = (WINDOW_EX_STYLE)PInvoke.GetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        var appWindow = exStyle.HasFlag(WINDOW_EX_STYLE.WS_EX_APPWINDOW);
        if (!appWindow)
        {
            if (exStyle.HasFlag(WINDOW_EX_STYLE.WS_EX_TOOLWINDOW) || exStyle.HasFlag(WINDOW_EX_STYLE.WS_EX_NOACTIVATE))
            {
                return false;
            }

            if (!PInvoke.GetWindow(hwnd, GET_WINDOW_CMD.GW_OWNER).IsNull)
            {
                return false;
            }
        }

        return PInvoke.GetWindowTextLength(hwnd) > 0 && !IgnoredClasses.Contains(WindowInfo.GetClassName(hwnd));
    }

    private static bool IsCloaked(HWND hwnd)
    {
        uint cloaked = 0;
        return PInvoke.DwmGetWindowAttribute(hwnd, DWMWINDOWATTRIBUTE.DWMWA_CLOAKED, &cloaked, sizeof(uint)).Succeeded
            && cloaked != 0;
    }

    /// <summary>System.AppUserModel.ID from the window's property store, or null.</summary>
    public static string? GetAppUserModelId(nint hwnd)
    {
        IPropertyStore? store = null;
        try
        {
            var iid = typeof(IPropertyStore).GUID;
            if (PInvoke.SHGetPropertyStoreForWindow(new HWND(hwnd), &iid, out var obj).Failed)
            {
                return null;
            }

            store = (IPropertyStore)obj;
            var key = PInvoke.PKEY_AppUserModel_ID;
            store.GetValue(&key, out var value);
            try
            {
                return PropVariants.ToStringOrNull(ref value);
            }
            finally
            {
                PInvoke.PropVariantClear(ref value);
            }
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            if (store is not null)
            {
                Marshal.ReleaseComObject(store);
            }
        }
    }


    /// <summary>
    /// AppUserModelID of a packaged (MSIX/Store) process such as Windows Terminal, whose windows
    /// often carry none. Null for classic Win32 processes.
    /// </summary>
    public static string? GetPackagedAppUserModelId(uint processId)
    {
        using var process = PInvoke.OpenProcess_SafeHandle(
            Windows.Win32.System.Threading.PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (process.IsInvalid)
        {
            return null;
        }

        Span<char> buffer = stackalloc char[256];
        uint length = (uint)buffer.Length;
        return PInvoke.GetApplicationUserModelId(process, ref length, buffer) == WIN32_ERROR.ERROR_SUCCESS && length > 1
            ? new string(buffer[..((int)length - 1)])
            : null;
    }

    private static readonly WNDENUMPROC s_collect = Collect;

    private static BOOL Collect(HWND hwnd, LPARAM lParam)
    {
        var list = (List<HWND>)GCHandle.FromIntPtr(lParam).Target!;
        list.Add(hwnd);
        return true;
    }
}

internal static unsafe class PropVariants
{
    public static string? ToStringOrNull(ref PROPVARIANT value)
    {
        if (value.Anonymous.Anonymous.vt == Windows.Win32.System.Variant.VARENUM.VT_EMPTY)
        {
            return null;
        }

        if (PInvoke.PropVariantToStringAlloc(value, out var text).Failed)
        {
            return null;
        }

        try
        {
            var s = text.ToString();
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }
        finally
        {
            PInvoke.CoTaskMemFree(text.Value);
        }
    }
}
