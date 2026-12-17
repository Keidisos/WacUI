using System.ComponentModel;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace WacUI.Interop;

/// <summary>
/// The Windows 11 Acrylic material (documented <c>DWMWA_SYSTEMBACKDROP_TYPE</c>) under a
/// WacUI surface. WPF layered windows (the Dock, the bars, the menus) cannot carry a DWM
/// backdrop, so each surface gets this plain window placed just below it in the Z order,
/// over the same rectangle: DWM blurs what is behind, the surface draws on top.
/// <para>
/// DWM only draws the backdrop for a window with a frame that looks active: the window has
/// a thin border (a sizing frame would cast a heavy shadow) whose non-client area is removed
/// (WM_NCCALCSIZE), and it answers every WM_NCACTIVATE as active, like the TopBar. It never
/// takes focus or clicks and has no Alt+Tab entry. Create and use it on the UI thread (its
/// messages come through the dispatcher loop).
/// </para>
/// </summary>
public sealed unsafe class GlassBackdrop : IDisposable
{
    private const string WindowClass = "WacUI.Glass";
    private const uint WM_MOUSEACTIVATE = 0x0021;
    private const uint WM_NCCALCSIZE = 0x0083;
    private const uint WM_NCHITTEST = 0x0084;
    private const int HTTRANSPARENT = -1;
    private const int MA_NOACTIVATE = 3;
    private const uint WM_SYSCOLORCHANGE = 0x0015;
    private const uint WM_SETTINGCHANGE = 0x001A;
    private const uint WM_ACTIVATEAPP = 0x001C;
    private const uint WM_DISPLAYCHANGE = 0x007E;
    private const uint WM_TIMER = 0x0113;
    private const uint WM_THEMECHANGED = 0x031A;
    private const uint WM_DWMCOMPOSITIONCHANGED = 0x031E;
    private const uint WM_DWMCOLORIZATIONCOLORCHANGED = 0x0320;
    private const uint WM_RENEW = 0x8000 + 0x47; // WM_APP + n: renew the material now

    /// <summary>Renewal once an activation change has settled (a panel taking the keyboard).</summary>
    private const nuint ActivationRenewal = 3;
    private const uint ActivationRenewalMs = 250;

    /// <summary>
    /// Renewals after a change of wallpaper or theme: Windows fades the new wallpaper in and
    /// applies the colours over a moment, so the material is renewed again once it is done.
    /// </summary>
    private static readonly (nuint Id, uint DelayMs)[] s_lateRenewals = [(1, 700), (2, 2500)];

    private static readonly WNDPROC s_wndProc = WndProc;
    private static readonly HashSet<nint> s_live = [];
    private static bool s_registered;
    private static ForegroundWindowHook? s_foreground;
    private static bool s_ownForeground;

    private HWND _hwnd;
    private PixelRect _rect;
    private bool _shown;

    public GlassBackdrop(bool dark, WindowCorners corners)
    {
        var instance = new HINSTANCE(PInvoke.GetModuleHandle((PCWSTR)null).Value);
        fixed (char* className = WindowClass)
        fixed (char* title = string.Empty)
        {
            if (!s_registered)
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

                s_registered = true;
            }

            _hwnd = PInvoke.CreateWindowEx(
                WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE | WINDOW_EX_STYLE.WS_EX_TOPMOST,
                className, title, WINDOW_STYLE.WS_POPUP | WINDOW_STYLE.WS_BORDER,
                0, 0, 0, 0, HWND.Null, HMENU.Null, instance, null);
        }

        if (_hwnd.IsNull)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateWindowEx failed");
        }

        s_live.Add(_hwnd);
        WatchForeground();
        Dwm.SetDarkMode(_hwnd, dark);
        Dwm.SetCorners(_hwnd, corners);
        Dwm.HideBorder(_hwnd); // the surface draws its own light rim
        IsSupported = Dwm.TryEnableAcrylic(_hwnd);
        // The client area now covers the whole window (WM_NCCALCSIZE below).
        PInvoke.SetWindowPos(_hwnd, HWND.Null, 0, 0, 0, 0,
            SET_WINDOW_POS_FLAGS.SWP_FRAMECHANGED | SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE |
            SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
        ShellWindowStyles.DrawAsActive(_hwnd);
    }

    public nint Handle => _hwnd;

    /// <summary>False when Windows refused the backdrop (older build): the surface should stay opaque.</summary>
    public bool IsSupported { get; }

    /// <summary>
    /// Shows the material over <paramref name="rect"/> (physical pixels), just below
    /// <paramref name="surface"/>. Does nothing when already there, unless <paramref name="restack"/>
    /// (the surface moved in the Z order): cheap enough to call on every layout pass.
    /// </summary>
    public void Show(PixelRect rect, nint surface, bool restack)
    {
        if (_hwnd.IsNull || (_shown && rect == _rect && !restack))
        {
            return;
        }

        var flags = SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW;
        if (_shown && rect == _rect)
        {
            flags |= SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE;
        }

        // Inserted after the (topmost) surface: right below it, in the topmost band.
        PInvoke.SetWindowPos(_hwnd, new HWND(surface), rect.Left, rect.Top, rect.Width, rect.Height, flags);
        if (!_shown)
        {
            // Hidden, it could not take the active look: a newly shown backdrop would start grey.
            ShellWindowStyles.DrawAsActive(_hwnd);
        }

        _rect = rect;
        _shown = true;
    }

    public void Hide()
    {
        if (_shown && !_hwnd.IsNull)
        {
            PInvoke.ShowWindow(_hwnd, SHOW_WINDOW_CMD.SW_HIDE);
        }

        _shown = false;
    }

    public void SetDark(bool dark)
    {
        if (!_hwnd.IsNull)
        {
            Dwm.SetDarkMode(_hwnd, dark);
            ShellWindowStyles.DrawAsActive(_hwnd);
        }
    }

    public void Dispose()
    {
        if (!_hwnd.IsNull)
        {
            s_live.Remove(_hwnd);
            PInvoke.DestroyWindow(_hwnd);
            _hwnd = HWND.Null;
        }
    }

    /// <summary>
    /// The keyboard moved to, from or between WacUI's windows (a panel opening, closing, or
    /// another one opening): DWM then draws the other backdrops inactive, a flat grey, while
    /// WacUI may stay the active app (no WM_ACTIVATEAPP). Every backdrop is renewed.
    /// </summary>
    private static void WatchForeground()
    {
        if (s_foreground is not null)
        {
            return;
        }

        try
        {
            s_foreground = new ForegroundWindowHook(ownProcess: true);
        }
        catch (InvalidOperationException)
        {
            return; // WM_ACTIVATEAPP still covers the app's activation
        }

        s_ownForeground = IsOwn(WindowInfo.GetForegroundWindow());
        s_foreground.ForegroundChanged += hwnd =>
        {
            var own = IsOwn(hwnd);
            var renew = own || s_ownForeground;
            s_ownForeground = own;
            if (!renew)
            {
                return; // between other apps: WacUI's look does not change
            }

            foreach (var live in s_live)
            {
                PInvoke.PostMessage(new HWND(live), WM_RENEW, default, default);
                PInvoke.SetTimer(new HWND(live), ActivationRenewal, ActivationRenewalMs, null);
            }
        };
    }

    private static bool IsOwn(nint hwnd) => hwnd != 0 && WindowInfo.GetProcessId(hwnd) == (uint)Environment.ProcessId;

    private static LRESULT WndProc(HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam)
    {
        switch (msg)
        {
            case WM_NCCALCSIZE when wParam.Value != 0:
                return new LRESULT(0); // no frame: the backdrop covers the whole rectangle
            case ShellWindowStyles.WM_NCACTIVATE:
                return new LRESULT(ShellWindowStyles.HandleNcActivate(hwnd, lParam.Value)); // always "active": blurred
            case WM_NCHITTEST:
                return new LRESULT(HTTRANSPARENT);
            case WM_MOUSEACTIVATE:
                return new LRESULT(MA_NOACTIVATE);

            // WacUI's windows were activated or deactivated (a menu, a panel opened): DWM may
            // then draw the material inactive, a flat grey. Renewed once the change is done.
            case WM_ACTIVATEAPP:
                PInvoke.PostMessage(hwnd, WM_RENEW, default, default);
                PInvoke.SetTimer(hwnd, ActivationRenewal, ActivationRenewalMs, null);
                return PInvoke.DefWindowProc(hwnd, msg, wParam, lParam);

            // New wallpaper, theme, colours or display: the material would keep the old look
            // until the next click on WacUI. Renewed now and once the change has settled.
            case WM_SETTINGCHANGE or WM_THEMECHANGED or WM_SYSCOLORCHANGE or WM_DISPLAYCHANGE
                or WM_DWMCOMPOSITIONCHANGED or WM_DWMCOLORIZATIONCOLORCHANGED:
                PInvoke.PostMessage(hwnd, WM_RENEW, default, default);
                foreach (var (id, delay) in s_lateRenewals)
                {
                    PInvoke.SetTimer(hwnd, id, delay, null);
                }

                return PInvoke.DefWindowProc(hwnd, msg, wParam, lParam);
            case WM_RENEW:
                Renew(hwnd);
                return new LRESULT(0);
            case WM_TIMER when wParam.Value == ActivationRenewal || s_lateRenewals.Any(r => r.Id == wParam.Value):
                PInvoke.KillTimer(hwnd, wParam.Value);
                Renew(hwnd);
                return new LRESULT(0);
            default:
                return PInvoke.DefWindowProc(hwnd, msg, wParam, lParam);
        }
    }

    /// <summary>
    /// Has DWM draw the material again. Drawing the window active or recomputing its frame is
    /// not enough once DWM has fallen back to the flat colour: the backdrop is switched off and
    /// on again, which DWM honours at once.
    /// </summary>
    private static void Renew(HWND hwnd)
    {
        if (!PInvoke.IsWindowVisible(hwnd))
        {
            return; // done when it is shown (Show)
        }

        Dwm.DisableBackdrop(hwnd);
        Dwm.TryEnableAcrylic(hwnd);
        ShellWindowStyles.DrawAsActive(hwnd);
    }
}
