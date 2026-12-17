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
/// <para>
/// No backdrop has square corners (DWMWCP_DONOTROUND): DWM turned such a backdrop (the
/// TopBar's) flat grey whenever another WacUI window opened (a panel, a menu), and kept it so,
/// whatever it answered to WM_NCACTIVATE. A square surface gets round corners cut off instead.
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
    private const uint WM_DISPLAYCHANGE = 0x007E;
    private const uint WM_TIMER = 0x0113;
    private const uint WM_THEMECHANGED = 0x031A;
    private const uint WM_DWMCOMPOSITIONCHANGED = 0x031E;
    private const uint WM_DWMCOLORIZATIONCOLORCHANGED = 0x0320;
    private const uint WM_RENEW = 0x8000 + 0x47; // WM_APP + n: renew the material now

    /// <summary>
    /// Renewals after a change of wallpaper or theme: Windows fades the new wallpaper in and
    /// applies the colours over a moment, so the material is renewed again once it is done.
    /// </summary>
    private static readonly (nuint Id, uint DelayMs)[] s_lateRenewals = [(1, 700), (2, 2500)];

    private static readonly WNDPROC s_wndProc = WndProc;
    private static bool s_registered;

    /// <summary>
    /// How far a square backdrop reaches past each side of its surface, at 96 DPI: more than
    /// the radius of its small round corners (4 px), so that they fall outside the surface.
    /// Only past a side with no screen beyond: DWM ignores window regions for the material, so
    /// a backdrop reaching onto a neighbouring screen would show there.
    /// </summary>
    private const int SquareBleed = 8;

    private readonly bool _square;
    private HWND _hwnd;
    private PixelRect _rect;
    private (int Left, int Right) _bleed;
    private byte _strength = 255;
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

        Dwm.SetDarkMode(_hwnd, dark);
        _square = corners == WindowCorners.Square;
        Dwm.SetCorners(_hwnd, _square ? WindowCorners.RoundSmall : corners);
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

        var bleed = _square ? BleedFor(rect, SquareBleed * (int)PInvoke.GetDpiForWindow(new HWND(surface)) / 96) : default;
        var flags = SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW;
        if (_shown && rect == _rect && bleed == _bleed)
        {
            flags |= SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE;
        }
        else if (_square)
        {
            ClipTo(rect, bleed);
        }

        // Inserted after the (topmost) surface: right below it, in the topmost band.
        PInvoke.SetWindowPos(_hwnd, new HWND(surface), rect.Left - bleed.Left, rect.Top, rect.Width + bleed.Left + bleed.Right, rect.Height, flags);
        _bleed = bleed;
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

    /// <summary>
    /// How strongly the material covers the desktop, 0 to 255: below 255 the window is faded
    /// (WS_EX_LAYERED with a constant alpha), so the desktop shows through sharper and the blur
    /// looks lighter. Windows offers no setting for the blur radius of its material.
    /// </summary>
    public void SetStrength(byte strength)
    {
        if (_hwnd.IsNull || strength == _strength)
        {
            return;
        }

        var style = (WINDOW_EX_STYLE)PInvoke.GetWindowLong(_hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        if (strength == 255)
        {
            // Full strength: a plain window again, as DWM draws it best.
            _ = PInvoke.SetWindowLong(_hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, (int)(style & ~WINDOW_EX_STYLE.WS_EX_LAYERED));
        }
        else
        {
            _ = PInvoke.SetWindowLong(_hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, (int)(style | WINDOW_EX_STYLE.WS_EX_LAYERED));
            PInvoke.SetLayeredWindowAttributes(_hwnd, new COLORREF(0), strength, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
        }

        _strength = strength;
    }

    public void SetDark(bool dark)
    {
        if (!_hwnd.IsNull)
        {
            Dwm.SetDarkMode(_hwnd, dark);
            ShellWindowStyles.DrawAsActive(_hwnd);
        }
    }

    /// <summary>
    /// The bleed past the left and right of <paramref name="rect"/>: <paramref name="bleed"/> on
    /// a side beyond which there is no screen (the round corners fall off the desktop), none on a
    /// side that touches another screen (the corners stay, a few pixels at the seam).
    /// </summary>
    private static (int Left, int Right) BleedFor(PixelRect rect, int bleed) =>
        (IsOffDesktop(new RECT { left = rect.Left - bleed, top = rect.Top, right = rect.Left, bottom = rect.Bottom }) ? bleed : 0,
         IsOffDesktop(new RECT { left = rect.Right, top = rect.Top, right = rect.Right + bleed, bottom = rect.Bottom }) ? bleed : 0);

    private static bool IsOffDesktop(RECT strip) =>
        PInvoke.MonitorFromRect(strip, Windows.Win32.Graphics.Gdi.MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONULL).IsNull;

    /// <summary>
    /// A square surface gets a backdrop with small round corners, wider than the surface by
    /// <paramref name="bleed"/> where no screen lies beyond, cut back to the surface by a window
    /// region (kept for the shadow and hit-testing: DWM draws the material over the whole window).
    /// </summary>
    private void ClipTo(PixelRect rect, (int Left, int Right) bleed)
    {
        var region = PInvoke.CreateRectRgn(bleed.Left, 0, bleed.Left + rect.Width, rect.Height);
        if (!region.IsNull && PInvoke.SetWindowRgn(_hwnd, region, true) == 0)
        {
            PInvoke.DeleteObject(region); // kept by the window only when set
        }
    }

    public void Dispose()
    {
        if (!_hwnd.IsNull)
        {
            PInvoke.DestroyWindow(_hwnd);
            _hwnd = HWND.Null;
        }
    }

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
            case WM_TIMER when s_lateRenewals.Any(r => r.Id == wParam.Value):
                PInvoke.KillTimer(hwnd, wParam.Value);
                Renew(hwnd);
                return new LRESULT(0);
            default:
                return PInvoke.DefWindowProc(hwnd, msg, wParam, lParam);
        }
    }

    /// <summary>
    /// Has DWM draw the material again, as a click on WacUI did: the backdrop is set again,
    /// the frame recomputed, and the window drawn active.
    /// </summary>
    private static void Renew(HWND hwnd)
    {
        if (!PInvoke.IsWindowVisible(hwnd))
        {
            return; // done when it is shown (Show)
        }

        Dwm.TryEnableAcrylic(hwnd);
        PInvoke.SetWindowPos(hwnd, HWND.Null, 0, 0, 0, 0,
            SET_WINDOW_POS_FLAGS.SWP_FRAMECHANGED | SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE |
            SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER);
        ShellWindowStyles.DrawAsActive(hwnd);
    }
}
