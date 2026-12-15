using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Extensions.Logging;
using WacUI.Core.Settings;
using WacUI.Core.Theme;
using WacUI.Interop;
using WacUI.Services;
using WacUI.Themes;
using WacUI.ViewModels;

namespace WacUI.Views;

/// <summary>
/// The menu bar: a non-activating, topmost window at the top of the primary monitor. In
/// overlap mode (default) it slides away when a window overlaps it and comes back while the
/// pointer touches the top edge; otherwise it is an AppBar that reserves its space.
/// </summary>
public partial class TopBarWindow : Window, IAutoHideSurface
{
    /// <summary>Bar height in device-independent pixels (scaled with the monitor DPI).</summary>
    public const double BarHeight = 28;

    private const int WM_ACTIVATE = 0x0006;
    private const int WM_SETTINGCHANGE = 0x001A;
    private const int WM_WINDOWPOSCHANGED = 0x0047;
    private const int WM_DISPLAYCHANGE = 0x007E;
    private const int WM_DPICHANGED = 0x02E0;
    private const nint SPI_SETWORKAREA = 0x002F;

    /// <summary>Height of the top-edge strip that brings the hidden bar back, in physical pixels.</summary>
    private const int RevealEdgePixels = 2;

    private readonly TopBarViewModel _viewModel;
    private readonly ThemeManager _theme;
    private readonly ThemeService _themeService;
    private readonly TopBarSettings _settings;
    private readonly OverlapWatcher _overlap;
    private readonly TaskbarHider _taskbar;
    private readonly ILogger<TopBarWindow> _logger;
    private readonly Popup[] _popups;
    private nint _hwnd;
    private AppBar? _appBar;
    private AutoHideController? _autoHide;
    private bool _dockPending;
    private bool _hiddenForFullScreen;
    private PixelRect _monitor;
    private int _thickness;

    public TopBarWindow(
        TopBarViewModel viewModel,
        ThemeManager theme,
        ThemeService themeService,
        AppSettings settings,
        OverlapWatcher overlap,
        TaskbarHider taskbar,
        TopBarTarget target,
        ILogger<TopBarWindow> logger)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _theme = theme;
        _themeService = themeService;
        _settings = settings.TopBar;
        _overlap = overlap;
        _taskbar = taskbar;
        MonitorDevice = target.MonitorDevice;
        _logger = logger;
        DataContext = viewModel;

        SourceInitialized += OnSourceInitialized;
        Closed += OnClosed;
        _theme.Applied += OnThemeApplied;

        _popups = [MenuPopup, CalendarPopup, BluetoothPopup, NetworkPopup, SoundPopup, BatteryPopup];
        foreach (var popup in _popups)
        {
            PopupKeyboard.Attach(popup);
            // An open popup keeps the bar on screen; closing it may let the bar hide.
            popup.Opened += (_, _) => _autoHide?.Evaluate();
            popup.Closed += (_, _) => _autoHide?.Evaluate();
        }

        MouseLeave += (_, _) => _autoHide?.Evaluate();
    }

    /// <summary>
    /// GDI name of the monitor this bar sits on (e.g. \\.\DISPLAY2); null for the primary
    /// monitor, the bar that also follows the taskbar.
    /// </summary>
    public string? MonitorDevice { get; }

    private bool IsPrimaryBar => MonitorDevice is null;

    private string BarName => IsPrimaryBar ? "Top bar" : $"Top bar {MonitorDevice}";

    // ----- Overlap mode (IAutoHideSurface) -----

    private PixelRect ShownRect => new(_monitor.Left, _monitor.Top, _monitor.Right, _monitor.Top + _thickness);

    PixelRect IAutoHideSurface.CoverZone => ShownRect;

    PixelRect IAutoHideSurface.KeepZone => ShownRect;

    PixelRect IAutoHideSurface.EdgeZone => new(_monitor.Left, _monitor.Top, _monitor.Right, _monitor.Top + RevealEdgePixels);

    bool IAutoHideSurface.IsBusy => _popups.Any(p => p.IsOpen);

    void IAutoHideSurface.ApplyHideProgress(double progress) =>
        ShellWindowStyles.PlaceTopmost(_hwnd, ShownRect.Offset(0, -(int)Math.Round(progress * _thickness)));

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
        // In overlap mode the AppBar reserves nothing: it is only registered for the shell's
        // notifications (full-screen apps, taskbar moves).
        _appBar.Register();
        if (_settings.AutoHide)
        {
            _autoHide = new AutoHideController(BarName, this, _overlap, _logger);
        }

        Dock();
        _autoHide?.Start();

        _viewModel.Start();
        _logger.LogInformation("{Bar} ready ({Mode})", BarName, _settings.AutoHide ? "overlap mode, hides under windows" : "space reserved");
    }

    private void OnThemeApplied(object? sender, ThemeSnapshot snapshot) => ApplyBackdrop(snapshot);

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
        var target = Monitors.GetAll().FirstOrDefault(m => IsPrimaryBar ? m.IsPrimary : m.DeviceName == MonitorDevice);
        if (target is null)
        {
            // Monitor unplugged: TopBarManager closes this bar on the display change.
            _logger.LogInformation("{Bar}: monitor gone, not placed", BarName);
            return;
        }
        var monitor = target.Bounds;
        // The target monitor's DPI, not the window's: a new bar starts on the primary monitor.
        var dpi = target.Dpi;
        var thickness = (int)Math.Round(BarHeight * dpi / 96.0);
        var changed = monitor != _monitor || thickness != _thickness;
        _monitor = monitor;
        _thickness = thickness;

        if (_autoHide is null)
        {
            var rect = _appBar.DockTop(monitor, thickness);
            _logger.LogInformation("{Bar} docked at {Rect} (monitor {Monitor}, {Dpi} DPI)", BarName, rect, monitor, dpi);
            return;
        }

        _autoHide.Reapply();
        _autoHide.Evaluate();
        if (changed)
        {
            _logger.LogInformation("{Bar} placed at {Rect}, overlap mode (monitor {Monitor}, {Dpi} DPI)", BarName, ShownRect, monitor, dpi);
        }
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
            _autoHide?.Suspend(true);
            Hide();
            _logger.LogInformation("Full-screen app detected ({Class}): bar hidden", cls);
        }
        else if (_hiddenForFullScreen)
        {
            _hiddenForFullScreen = false;
            Show();
            _autoHide?.Suspend(false);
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

        if ((uint)msg == TaskbarWindows.TaskbarCreatedMessage)
        {
            // Explorer restarted: register with the new shell and hide its new taskbar.
            _logger.LogInformation("Explorer (re)created the taskbar");
            _appBar?.Reregister();
            ScheduleDock("Explorer restarted");
            if (IsPrimaryBar)
            {
                _taskbar.OnTaskbarCreated();
            }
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
                // Only a space-reserving bar talks position with the shell (not every slide frame).
                if (_autoHide is null)
                {
                    _appBar?.NotifyWindowPosChanged();
                }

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
                if (wParam == SPI_SETWORKAREA)
                {
                    ScheduleDock("work area change");
                }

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
        _theme.Applied -= OnThemeApplied;
        _autoHide?.Stop();
        _appBar?.Unregister();
        _logger.LogInformation("{Bar} closed, AppBar space released", BarName);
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
