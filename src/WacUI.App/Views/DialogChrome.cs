using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using WacUI.Core.Theme;
using WacUI.Interop;
using WacUI.Themes;

namespace WacUI.Views;

/// <summary>
/// Shared look of WacUI dialogs: rounded Windows 11 corners and shadow, Acrylic backdrop
/// following the theme, draggable from anywhere.
/// </summary>
internal static class DialogChrome
{
    public static void Attach(Window window, ThemeManager theme)
    {
        nint hwnd = 0;
        EventHandler<ThemeSnapshot> onTheme = (_, snapshot) => Apply(hwnd, snapshot);

        window.SourceInitialized += (_, _) =>
        {
            hwnd = new WindowInteropHelper(window).Handle;
            HwndSource.FromHwnd(hwnd).CompositionTarget.BackgroundColor = Colors.Transparent;
            Dwm.SetCorners(hwnd, WindowCorners.Round);
            Apply(hwnd, theme.Current);
            theme.Applied += onTheme;
        };
        window.Closed += (_, _) => theme.Applied -= onTheme;

        window.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                window.DragMove();
            }
        };
    }

    private static void Apply(nint hwnd, ThemeSnapshot theme)
    {
        if (hwnd == 0)
        {
            return;
        }
        Dwm.SetDarkMode(hwnd, theme.Theme == AppTheme.Dark);
        if (theme.TransparencyEnabled)
        {
            Dwm.TryEnableAcrylic(hwnd);
        }
        else
        {
            Dwm.DisableBackdrop(hwnd);
        }
    }
}
