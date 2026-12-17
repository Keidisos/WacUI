using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Extensions.Logging;
using WacUI.Core.Settings;
using WacUI.Core.Theme;
using WacUI.Core.TopBar;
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
public partial class TopBarWindow : Window, IAutoHideSurface, IShellBar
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
    private readonly ThemeService _themeService;
    private readonly TopBarSettings _settings;
    private readonly OverlapWatcher _overlap;
    private readonly TaskbarHider _taskbar;
    private readonly ILogger<TopBarWindow> _logger;
    private readonly GlassSurface _glass;
    private readonly Popup[] _popups;
    private nint _hwnd;
    private AppBar? _appBar;
    private AutoHideController? _autoHide;
    private bool _dockPending;
    private bool _hiddenForFullScreen;
    private PixelRect _monitor;
    private int _thickness;
    private DateTime _readyAt = DateTime.MaxValue;
    private TrayIconViewModel? _pressedTrayIcon;
    private bool _pressedTrayDouble;
    private readonly TopBarArranger _arranger;
    private FrameworkElement? _trayDragCell;
    private Point _trayPressPoint;
    private bool _trayDragging;
    private bool _menuOpen;

    public TopBarWindow(
        TopBarViewModel viewModel,
        ThemeService themeService,
        AppSettings settings,
        OverlapWatcher overlap,
        TaskbarHider taskbar,
        BarTarget target,
        TopBarLayoutService layouts,
        ILogger<TopBarWindow> logger)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _themeService = themeService;
        _settings = settings.TopBar;
        _overlap = overlap;
        _taskbar = taskbar;
        MonitorDevice = target.MonitorDevice;
        _logger = logger;
        DataContext = viewModel;

        SourceInitialized += OnSourceInitialized;
        Closed += OnClosed;
        // Square: the bar spans the whole width of the screen.
        _glass = Glass.Attach(Root, WindowCorners.Square);

        _popups = [MenuPopup, CalendarPopup, TrayPopup, BluetoothPopup, NetworkPopup, SoundPopup, BatteryPopup, NotificationsPopup, PowerPopup, ControlCenterPopup];
        foreach (var popup in _popups)
        {
            PopupKeyboard.Attach(popup);
            Motion.Attach(popup);
            Glass.Attach(popup);
            // An open popup keeps the bar on screen; closing it may let the bar hide.
            popup.Opened += (_, _) => _autoHide?.Evaluate();
            popup.Closed += (_, _) =>
            {
                // A panel holds itself open while it shows a menu (Wi-Fi options): whatever
                // happened meanwhile, it opens next time closing on a click elsewhere.
                popup.StaysOpen = false;
                _autoHide?.Evaluate();
            };
        }

        MouseLeave += (_, _) => _autoHide?.Evaluate();
        Root.MouseRightButtonUp += OnBarRightClick;

        _arranger = new TopBarArranger(
            Root,
            DropCaret,
            [(TopBarZone.Left, LeftZoneFrame, LeftZone), (TopBarZone.Center, CenterZoneFrame, CenterZone), (TopBarZone.Right, RightZoneFrame, RightZone)],
            new Dictionary<string, FrameworkElement>
            {
                [TopBarItems.Menu] = LogoButton,
                [TopBarItems.AppName] = AppNameText,
                [TopBarItems.Tray] = TrayButton,
                [TopBarItems.Bluetooth] = BluetoothButton,
                [TopBarItems.Network] = NetworkButton,
                [TopBarItems.Sound] = SoundButton,
                [TopBarItems.Battery] = BatteryButton,
                [TopBarItems.Clock] = ClockButton,
                [TopBarItems.Notifications] = NotificationsButton,
                [TopBarItems.Power] = PowerButton,
                [TopBarItems.ControlCenter] = ControlCenterButton,
            },
            CreatePin,
            layouts,
            viewModel.Tray);
        _arranger.Apply();

        // The items move when a zone changes width (clock, chevron shown or not, rearranged).
        LeftZone.SizeChanged += (_, _) => UpdateTrayAnchor();
        CenterZone.SizeChanged += (_, _) => UpdateTrayAnchor();
        RightZone.SizeChanged += (_, _) => UpdateTrayAnchor();
    }

    /// <summary>
    /// GDI name of the monitor this bar sits on (e.g. \\.\DISPLAY2); null for the primary
    /// monitor, the bar that also follows the taskbar.
    /// </summary>
    public string? MonitorDevice { get; }

    public event EventHandler? RecreateRequested;

    private bool IsPrimaryBar => MonitorDevice is null;

    private string BarName => IsPrimaryBar ? "Top bar" : $"Top bar {MonitorDevice}";

    // ----- Overlap mode (IAutoHideSurface) -----

    private PixelRect ShownRect => new(_monitor.Left, _monitor.Top, _monitor.Right, _monitor.Top + _thickness);

    PixelRect IAutoHideSurface.CoverZone => ShownRect;

    PixelRect IAutoHideSurface.KeepZone => ShownRect;

    PixelRect IAutoHideSurface.EdgeZone => new(_monitor.Left, _monitor.Top, _monitor.Right, _monitor.Top + RevealEdgePixels);

    bool IAutoHideSurface.IsBusy => _popups.Any(p => p.IsOpen) || _arranger.IsDragging || _menuOpen;

    void IAutoHideSurface.ApplyHideProgress(double progress) =>
        ShellWindowStyles.PlaceTopmost(_hwnd, ShownRect.Offset(0, -(int)Math.Round(progress * _thickness)));

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        var source = HwndSource.FromHwnd(_hwnd);
        source.AddHook(WndProc);
        ShellWindowStyles.Apply(_hwnd, noActivate: true);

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
        _readyAt = DateTime.UtcNow;
#if DEBUG
        var args = Environment.GetCommandLineArgs();
        var openTray = args.Contains("--open-tray", StringComparer.OrdinalIgnoreCase);
        var openNotifications = args.Contains("--open-notifications", StringComparer.OrdinalIgnoreCase);
        var openPower = args.Contains("--open-power", StringComparer.OrdinalIgnoreCase);
        var openControl = args.Contains("--open-control", StringComparer.OrdinalIgnoreCase);
        var openBarMenu = args.Contains("--open-bar-menu", StringComparer.OrdinalIgnoreCase);
        if (IsPrimaryBar && (openTray || openNotifications || openPower || openControl || openBarMenu || args.Contains("--open-menu", StringComparer.OrdinalIgnoreCase)))
        {
            // Debug: opens the notification area (once the apps have sent their icons), the notifications, the power menu, the control centre, the bar's context menu (at the pointer) or the WacUI menu.
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                if (openTray)
                {
                    _viewModel.IsTrayOpen = true;
                }
                else if (openNotifications)
                {
                    _viewModel.Notifications.IsOpen = true;
                }
                else if (openPower)
                {
                    _viewModel.IsPowerOpen = true;
                }
                else if (openControl)
                {
                    _viewModel.ControlCenter.IsOpen = true;
                }
                else if (openBarMenu)
                {
                    OpenBarMenu();
                }
                else
                {
                    _viewModel.IsMenuOpen = true;
                }
            };
            timer.Start();
        }
#endif
        _logger.LogInformation("{Bar} ready ({Mode})", BarName, _settings.AutoHide ? "overlap mode, hides under windows" : "space reserved");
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
            // Monitor unplugged: ShellBarsManager closes this bar on the display change.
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
            UpdateTrayAnchor();
            _logger.LogInformation("{Bar} docked at {Rect} (monitor {Monitor}, {Dpi} DPI)", BarName, rect, monitor, dpi);
            return;
        }

        _autoHide.Reapply();
        _autoHide.Evaluate();
        UpdateTrayAnchor();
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
                if (ShellBarDpi.IsLiveScaleChange(_readyAt))
                {
                    _logger.LogInformation("{Bar}: DPI changed to {Dpi}", BarName, (int)(wParam & 0xFFFF));
                    RecreateRequested?.Invoke(this, EventArgs.Empty);
                }
                else
                {
                    ScheduleDock("DPI change");
                }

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

    // ----- Notification area -----

    /// <summary>
    /// Tells apps that ask where their icon is (to place their own pop-up) the chevron's place
    /// on the primary bar, where the bar shows when not hidden. Screen pixels.
    /// </summary>
    private void UpdateTrayAnchor()
    {
        if (!IsPrimaryBar || _thickness == 0 || !_viewModel.Tray.IsEnabled)
        {
            return;
        }

        FrameworkElement anchor = TrayButton.IsVisible ? TrayButton : RightZone;
        var scale = _thickness / BarHeight;
        var origin = anchor.TranslatePoint(new Point(0, 0), Root);
        var left = ShownRect.Left + (int)Math.Round(origin.X * scale);
        var width = (int)Math.Round((TrayButton.IsVisible ? anchor.ActualWidth : 0) * scale);
        _viewModel.Tray.SetIconAnchor(new PixelRect(left, ShownRect.Top, left + Math.Max(width, 1), ShownRect.Bottom));
    }

    // ----- Context menu of the bar -----

    /// <summary>
    /// Right-click on empty bar space: a short menu with Task Manager. Items keep their own
    /// right-click (tray icons), and clicks inside a drop-down never get here.
    /// </summary>
    private void OnBarRightClick(object sender, MouseButtonEventArgs e)
    {
        if (_menuOpen || _arranger.IsDragging || !IsEmptyBarSpace(e.OriginalSource as DependencyObject))
        {
            return;
        }

        OpenBarMenu();
        e.Handled = true;
    }

    private void OpenBarMenu()
    {
        _viewModel.CloseAllPopups();
        var menu = new ContextMenu { Placement = PlacementMode.MousePoint };
        Glass.Attach(menu);
        var taskManager = new MenuItem { Header = "Gestionnaire des tâches" };
        taskManager.Click += (_, _) => _viewModel.OpenTaskManagerCommand.Execute(null);
        menu.Items.Add(taskManager);

        // As in the Dock: the bar never activates, so bring it to the foreground first (allowed
        // right after a click on it) for the menu to capture the mouse and close on a click
        // elsewhere; give the keyboard back to the previous app afterwards.
        var previous = WindowInfo.GetForegroundWindow();
        WindowInfo.TryActivate(_hwnd);
        menu.Closed += (_, _) =>
        {
            _menuOpen = false;
            if (WindowInfo.GetForegroundWindow() == _hwnd && previous != 0 && TopLevelWindows.Exists(previous))
            {
                WindowInfo.TryActivate(previous);
            }

            _autoHide?.Evaluate();
        };
        menu.Opened += (_, _) => Motion.Appear(menu, -Motion.Slide); // drops from the bar
        _menuOpen = true;
        menu.IsOpen = true;
        _logger.LogDebug("{Bar}: context menu opened", BarName);
    }

    /// <summary>
    /// True for the bar's background and its zones, false for an item of a zone and for
    /// anything outside the bar's own visual tree (drop-down contents route their events
    /// through the bar too).
    /// </summary>
    private bool IsEmptyBarSpace(DependencyObject? source)
    {
        for (var node = source; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node == Root)
            {
                return true;
            }

            if (VisualTreeHelper.GetParent(node) is { } parent && (parent == LeftZone || parent == CenterZone || parent == RightZone))
            {
                return false;
            }
        }

        return false;
    }

    private void OnTrayIconMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TrayIconViewModel icon } element)
        {
            _pressedTrayIcon = icon;
            _pressedTrayDouble = e.ChangedButton == MouseButton.Left && e.ClickCount == 2;
            // An icon of the chevron list may be dragged into the bar (those already in the
            // bar are moved by the arranger).
            _trayDragCell = e.ChangedButton == MouseButton.Left && element.Name == "Cell" ? element : null;
            _trayPressPoint = e.GetPosition(element);
            e.Handled = true;
        }
    }

    // The whole click goes to the app on release: it may take the foreground (and close this
    // list) as soon as it gets the first message.
    private void OnTrayIconMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_trayDragging && sender == _trayDragCell)
        {
            _trayDragging = false;
            _trayDragCell = null;
            ((FrameworkElement)sender).ReleaseMouseCapture();
            if (_arranger.DropExternal())
            {
                _viewModel.IsTrayOpen = false;
            }

            e.Handled = true;
            return;
        }

        _trayDragCell = null;
        if (sender is FrameworkElement { DataContext: TrayIconViewModel icon } element && icon == _pressedTrayIcon)
        {
            _viewModel.Tray.Click(icon, e.ChangedButton, _pressedTrayDouble, IconCenter(element));
            e.Handled = true;
        }

        _pressedTrayIcon = null;
    }

    private void OnTrayIconMouseMove(object sender, MouseEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TrayIconViewModel icon } element)
        {
            return;
        }

        if (sender == _trayDragCell && e.LeftButton == MouseButtonState.Pressed)
        {
            var point = e.GetPosition(element);
            if (!_trayDragging && (Math.Abs(point.X - _trayPressPoint.X) > 5 || Math.Abs(point.Y - _trayPressPoint.Y) > 5))
            {
                _trayDragging = true;
                _pressedTrayIcon = null; // a drag, not a click for the app
                element.CaptureMouse();
                _arranger.BeginExternal(icon.PinId);
            }

            if (_trayDragging)
            {
                _arranger.TrackExternal(e.GetPosition(Root));
                return;
            }
        }

        _viewModel.Tray.Hover(icon, IconCenter(element));
    }

    private void OnTrayIconLostCapture(object sender, MouseEventArgs e)
    {
        if (_trayDragging && sender == _trayDragCell)
        {
            _trayDragging = false;
            _trayDragCell = null;
            _arranger.CancelExternal();
        }
    }

    /// <summary>A notification-area icon pinned to the bar: same clicks as in the list.</summary>
    private FrameworkElement CreatePin()
    {
        var image = new Image { Width = 16, Height = 16 };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        image.SetBinding(Image.SourceProperty, nameof(TrayIconViewModel.Image));

        var pin = new Border
        {
            Height = 22,
            Padding = new Thickness(7, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(5),
            Background = Brushes.Transparent,
            Child = image,
        };
        pin.SetBinding(ToolTipProperty, nameof(TrayIconViewModel.Tip));
        pin.SetBinding(ToolTipService.IsEnabledProperty, nameof(TrayIconViewModel.HasTip));
        // Hidden while its app does not run (no icon to show); its place is kept.
        pin.SetBinding(VisibilityProperty, new Binding(nameof(TrayIconViewModel.IsVisible))
        {
            Converter = (IValueConverter)Resources["Visible"],
            FallbackValue = Visibility.Collapsed,
        });
        pin.MouseEnter += (_, _) => pin.SetResourceReference(Border.BackgroundProperty, "Bar.Hover");
        pin.MouseLeave += (_, _) => pin.Background = Brushes.Transparent;
        pin.MouseDown += OnTrayIconMouseDown;
        pin.MouseUp += OnTrayIconMouseUp;
        pin.MouseMove += OnTrayIconMouseMove;
        return pin;
    }

    private static Point IconCenter(FrameworkElement element) =>
        element.PointToScreen(new Point(element.ActualWidth / 2, element.ActualHeight / 2));

    // Mouse wheel over the sound icon changes the volume, as with the Windows tray icon.
    private void OnSoundWheel(object sender, MouseWheelEventArgs e)
    {
        _viewModel.Sound.OnWheel(e.Delta);
        e.Handled = true;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _arranger.Dispose();
        _glass.Dispose();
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
