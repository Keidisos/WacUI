using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

namespace WacUI.Interop;

/// <summary>
/// Registers a window as a shell AppBar (SHAppBarMessage) so Windows reserves its
/// space: maximised windows stop below it, like they stop above the taskbar.
/// </summary>
public sealed class AppBar : IDisposable
{
    private const string CallbackMessageName = "WacUI.AppBarCallback";

    // Every registered bar, so crash handlers can release the reserved space from any thread.
    private static readonly ConcurrentDictionary<nint, byte> s_registered = new();

    private static readonly HWND HwndTopmost = new(-1);

    private readonly HWND _hwnd;

    public AppBar(nint hwnd)
    {
        _hwnd = new HWND(hwnd);
        CallbackMessage = PInvoke.RegisterWindowMessage(CallbackMessageName);
    }

    /// <summary>Message id the shell uses to notify this bar (handle it in the window procedure).</summary>
    public uint CallbackMessage { get; }

    public bool IsRegistered { get; private set; }

    /// <summary>Another AppBar or the taskbar moved: call <see cref="DockTop"/> again.</summary>
    public event EventHandler? PositionChanged;

    /// <summary>A full-screen app opened (true) or closed (false) on this bar's monitor.</summary>
    public event EventHandler<bool>? FullScreenChanged;

    public void Register()
    {
        if (IsRegistered)
        {
            return;
        }
        var data = NewData();
        data.uCallbackMessage = CallbackMessage;
        if (PInvoke.SHAppBarMessage(PInvoke.ABM_NEW, ref data) == 0)
        {
            throw new InvalidOperationException("SHAppBarMessage(ABM_NEW) failed: window is already an AppBar.");
        }
        IsRegistered = true;
        s_registered[_hwnd] = 0;
    }

    /// <summary>
    /// Reserves <paramref name="thickness"/> pixels at the top of <paramref name="monitor"/>,
    /// then moves the window there. Returns the final rectangle.
    /// </summary>
    public PixelRect DockTop(PixelRect monitor, int thickness)
    {
        var data = NewData();
        data.uEdge = PInvoke.ABE_TOP;
        data.rc = new RECT(monitor.Left, monitor.Top, monitor.Right, monitor.Top + thickness);

        // The shell may move the proposed rectangle (e.g. below another top AppBar).
        PInvoke.SHAppBarMessage(PInvoke.ABM_QUERYPOS, ref data);
        data.rc.bottom = data.rc.top + thickness;
        PInvoke.SHAppBarMessage(PInvoke.ABM_SETPOS, ref data);

        var rc = data.rc;
        PInvoke.SetWindowPos(_hwnd, HwndTopmost, rc.left, rc.top, rc.right - rc.left, rc.bottom - rc.top,
            SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);

        return new PixelRect(rc.left, rc.top, rc.right, rc.bottom);
    }

    /// <summary>
    /// Reserves <paramref name="thickness"/> pixels at the bottom of <paramref name="monitor"/>
    /// (above the taskbar if it is there) and returns that area. The window is not moved:
    /// the Dock is taller than its reserved strip (magnified icons overflow above it).
    /// </summary>
    public PixelRect ReserveBottom(PixelRect monitor, int thickness)
    {
        var data = NewData();
        data.uEdge = PInvoke.ABE_BOTTOM;
        data.rc = new RECT(monitor.Left, monitor.Bottom - thickness, monitor.Right, monitor.Bottom);

        PInvoke.SHAppBarMessage(PInvoke.ABM_QUERYPOS, ref data);
        data.rc.top = data.rc.bottom - thickness;
        PInvoke.SHAppBarMessage(PInvoke.ABM_SETPOS, ref data);

        var rc = data.rc;
        return new PixelRect(rc.left, rc.top, rc.right, rc.bottom);
    }

    /// <summary>
    /// Registers again after Explorer restarted (TaskbarCreated): the new shell does not know
    /// the bars registered with the old one. Call the placement method afterwards.
    /// </summary>
    public void Reregister()
    {
        if (IsRegistered)
        {
            Remove(_hwnd);
            IsRegistered = false;
        }

        Register();
    }

    /// <summary>Must be forwarded from WM_ACTIVATE.</summary>
    public void NotifyActivated()
    {
        if (IsRegistered)
        {
            var data = NewData();
            PInvoke.SHAppBarMessage(PInvoke.ABM_ACTIVATE, ref data);
        }
    }

    /// <summary>Must be forwarded from WM_WINDOWPOSCHANGED.</summary>
    public void NotifyWindowPosChanged()
    {
        if (IsRegistered)
        {
            var data = NewData();
            PInvoke.SHAppBarMessage(PInvoke.ABM_WINDOWPOSCHANGED, ref data);
        }
    }

    /// <summary>Handles the shell notification. Returns true if <paramref name="msg"/> was the callback.</summary>
    public bool HandleMessage(uint msg, nint wParam, nint lParam)
    {
        if (msg != CallbackMessage)
        {
            return false;
        }
        switch ((uint)wParam)
        {
            case PInvoke.ABN_POSCHANGED:
                PositionChanged?.Invoke(this, EventArgs.Empty);
                break;
            case PInvoke.ABN_FULLSCREENAPP:
                FullScreenChanged?.Invoke(this, lParam != 0);
                break;
        }
        return true;
    }

    public void Unregister()
    {
        if (!IsRegistered)
        {
            return;
        }
        Remove(_hwnd);
        IsRegistered = false;
    }

    /// <summary>Emergency path (crash handlers): releases every reserved area. Never throws.</summary>
    public static void RemoveAll()
    {
        foreach (var hwnd in s_registered.Keys)
        {
            try
            {
                Remove(new HWND(hwnd));
            }
            catch
            {
                // Best effort.
            }
        }
    }

    private static void Remove(HWND hwnd)
    {
        var data = new APPBARDATA { cbSize = (uint)Marshal.SizeOf<APPBARDATA>(), hWnd = hwnd };
        PInvoke.SHAppBarMessage(PInvoke.ABM_REMOVE, ref data);
        s_registered.TryRemove(hwnd, out _);
    }

    private APPBARDATA NewData() => new() { cbSize = (uint)Marshal.SizeOf<APPBARDATA>(), hWnd = _hwnd };

    public void Dispose() => Unregister();
}
