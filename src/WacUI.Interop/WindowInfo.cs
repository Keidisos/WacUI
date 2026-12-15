using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;

namespace WacUI.Interop;

/// <summary>Read-only information about other applications' windows.</summary>
public static unsafe class WindowInfo
{
    public static nint GetForegroundWindow() => PInvoke.GetForegroundWindow();

    /// <summary>
    /// Brings one of WacUI's own windows to the foreground. Windows allows it right after
    /// the user clicked WacUI (the process received the last input event).
    /// </summary>
    public static bool TryActivate(nint hwnd) => PInvoke.SetForegroundWindow(new HWND(hwnd));

    /// <summary>Window rectangle in physical pixels (empty if the window is gone).</summary>
    public static PixelRect GetWindowRect(nint hwnd) =>
        PInvoke.GetWindowRect(new HWND(hwnd), out var r) ? new PixelRect(r.left, r.top, r.right, r.bottom) : default;

    /// <summary>Mouse cursor position on the virtual screen, in physical pixels.</summary>
    public static (int X, int Y) GetCursorPosition() =>
        PInvoke.GetCursorPos(out var p) ? (p.X, p.Y) : (int.MinValue, int.MinValue);

    public static uint GetProcessId(nint hwnd)
    {
        uint pid;
        PInvoke.GetWindowThreadProcessId(new HWND(hwnd), &pid);
        return pid;
    }

    public static string GetTitle(nint hwnd)
    {
        var handle = new HWND(hwnd);
        var length = PInvoke.GetWindowTextLength(handle);
        if (length <= 0)
        {
            return string.Empty;
        }
        var buffer = new char[length + 1];
        fixed (char* p = buffer)
        {
            var copied = PInvoke.GetWindowText(handle, p, buffer.Length);
            return new string(p, 0, copied);
        }
    }

    public static string GetClassName(nint hwnd)
    {
        var buffer = stackalloc char[256];
        var length = PInvoke.GetClassName(new HWND(hwnd), buffer, 256);
        return new string(buffer, 0, length);
    }

    /// <summary>Full path of the process executable, or null (protected/system process).</summary>
    public static string? GetProcessPath(uint processId)
    {
        if (processId == 0)
        {
            return null;
        }

        using var process = PInvoke.OpenProcess_SafeHandle(
            PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (process.IsInvalid)
        {
            return null;
        }

        Span<char> buffer = stackalloc char[1024];
        uint size = (uint)buffer.Length;
        return PInvoke.QueryFullProcessImageName(process, PROCESS_NAME_FORMAT.PROCESS_NAME_WIN32, buffer, ref size)
            ? new string(buffer[..(int)size])
            : null;
    }
}
