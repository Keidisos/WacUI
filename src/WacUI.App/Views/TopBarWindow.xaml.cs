using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Extensions.Logging;
using WacUI.Core.Theme;
using WacUI.Interop;
using WacUI.Themes;
using WacUI.ViewModels;

namespace WacUI.Views;

/// <summary>
/// The menu bar: a non-activating, topmost AppBar docked at the top of the primary monitor.
/// </summary>
public partial class TopBarWindow : Window
{
    /// <summary>Bar height in device-independent pixels (scaled with the monitor DPI).</summary>
    public const double BarHeight = 28;

    private const int WM_ACTIVATE = 0x0006;
    private const int WM_SETTINGCHANGE = 0x001A;
    private const int WM_WINDOWPOSCHANGED = 0x0047;
    private const int WM_DISPLAYCHANGE = 0x007E;
    private const int WM_DPICHANGED = 0x02E0;

    private readonly TopBarViewModel _viewModel;
    private readonly ThemeManager _theme;
    private readonly ThemeService _themeService;
    private readonly ILogger<TopBarWindow> _logger;
    private nint _hwnd;
    private AppBar? _appBar;
    private bool _dockPending;
    private bool _hiddenForFullScreen;

    public TopBarWindow(TopBarViewModel viewModel, ThemeManager theme, ThemeService themeService, ILogger<TopBarWindow> logger)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _theme = theme;
        _themeService = themeService;
        _logger = logger;
        DataContext = viewModel;

        SourceInitialized += OnSourceInitialized;
        Closed += OnClosed;
        _theme.Applied += (_, snapshot) => ApplyBackdrop(snapshot);

        PopupKeyboard.Attach(MenuPopup);
        PopupKeyboard.Attach(CalendarPopup);
        PopupKeyboard.Attach(BluetoothPopup);
        PopupKeyboard.Attach(NetworkPopup);
        PopupKeyboard.Attach(SoundPopup);
        PopupKeyboard.Attach(BatteryPopup);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        var source = HwndSource.FromHwnd(_hwnd);
        source.AddHook(WndProc);
        // Let DWM paint the backdrop behind the (transparent) WPF content.
        source.CompositionTarget.BackgroundColor = Colors.Transparent;

        ShellWindowStyles.Apply(_hwnd, noActivate: true);
        Dwm.SetCorners(_hwnd, WindowCorners.Square);
        Dwm.HideBorder(_hwnd);
        ApplyBackdrop(_theme.Current);

        _appBar = new AppBar(_hwnd);
        _appBar.PositionChanged += (_, _) => ScheduleDock("shell position change");
        _appBar.FullScreenChanged += (_, fullScreen) => OnFullScreenChanged(fullScreen);
        _appBar.Register();
        Dock();

        _viewModel.Start();
        _logger.LogInformation("Top bar ready");
    }

    private void ApplyBackdrop(ThemeSnapshot theme)
    {
        if (_hwnd == 0)
        {
            return;
        }
        Dwm.SetDarkMode(_hwnd, theme.Theme == AppTheme.Dark);
        if (theme.TransparencyEnabled)
        {
            var ok = Dwm.TryEnableAcrylic(_hwnd);
            ShellWindowStyles.DrawAsActive(_hwnd);
            _logger.LogInformation("Acrylic backdrop {Result}", ok ? "enabled" : "unavailable");
        }
        else
        {
            Dwm.DisableBackdrop(_hwnd);
            _logger.LogInformation("Transparency effects are off: opaque bar");
        }
    }

    private void Dock()
    {
        _dockPending = false;
        if (_appBar is null)
        {
            return;
        }
        var monitor = Monitors.GetPrimaryBounds();
        var dpi = Monitors.GetDpi(_hwnd);
        var thickness = (int)Math.Round(BarHeight * dpi / 96.0);
        var rect = _appBar.DockTop(monitor, thickness);
        _logger.LogInformation("Docked at {Rect} (monitor {Monitor}, {Dpi} DPI)", rect, monitor, dpi);
    }

    // Coalesces bursts of shell/display notifications into one re-dock.
    private void ScheduleDock(string reason)
    {
        if (_dockPending)
        {
            return;
        }
        _dockPending = true;
        _logger.LogDebug("Re-dock scheduled ({Reason})", reason);
        Dispatcher.BeginInvoke(Dock, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void OnFullScreenChanged(bool fullScreen)
    {
        if (fullScreen)
        {
            // The shell also reports the desktop as "full screen": ignore it.
            var cls = WindowInfo.GetClassName(WindowInfo.GetForegroundWindow());
            if (cls is "Progman" or "WorkerW")
            {
                return;
            }
            _hiddenForFullScreen = true;
            _viewModel.CloseAllPopups();
            Hide();
            _logger.LogInformation("Full-screen app detected ({Class}): bar hidden", cls);
        }
        else if (_hiddenForFullScreen)
        {
            _hiddenForFullScreen = false;
            Show();
            ScheduleDock("full-screen app closed");
            _logger.LogInformation("Full-screen app closed: bar shown");
        }
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (_appBar?.HandleMessage((uint)msg, wParam, lParam) == true)
        {
            handled = true;
            return 0;
        }

        switch (msg)
        {
            case ShellWindowStyles.WM_NCACTIVATE:
                // Keep the Acrylic backdrop in its active (translucent) state.
                handled = true;
                return ShellWindowStyles.HandleNcActivate(hwnd, lParam);
            case WM_ACTIVATE:
                _appBar?.NotifyActivated();
                break;
            case WM_WINDOWPOSCHANGED:
                _appBar?.NotifyWindowPosChanged();
                break;
            case WM_DISPLAYCHANGE:
                ScheduleDock("display change");
                break;
            case WM_DPICHANGED:
                ScheduleDock("DPI change");
                break;
            case WM_SETTINGCHANGE:
                // Light/dark switch, transparency toggle...: ThemeService raises Changed if needed.
                _themeService.Refresh();
                break;
        }
        return 0;
    }

    // Mouse wheel over the sound icon changes the volume, as with the Windows tray icon.
    private void OnSoundWheel(object sender, MouseWheelEventArgs e)
    {
        _viewModel.Sound.OnWheel(e.Delta);
        e.Handled = true;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _appBar?.Unregister();
        _logger.LogInformation("Top bar closed, AppBar space released");
    }
}

/// <summary>
/// Gives a drop-down the keyboard while it is open (Esc closes it), like a macOS menu.
/// The bar itself never takes focus.
/// </summary>
internal static class PopupKeyboard
{
    public static void Attach(Popup popup)
    {
        popup.Opened += (_, _) =>
        {
            if (PresentationSource.FromVisual(popup.Child) is HwndSource source)
            {
                WindowInfo.TryActivate(source.Handle);
                popup.Child.Focusable = true;
                Keyboard.Focus(popup.Child);
            }
        };
        popup.Child.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                popup.IsOpen = false;
                e.Handled = true;
            }
        };
    }
}
