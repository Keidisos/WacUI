using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Extensions.Logging;
using WacUI.Controls;
using WacUI.Core.Dock;
using WacUI.Core.Settings;
using WacUI.Interop;
using WacUI.Services;
using WacUI.Themes;
using WacUI.ViewModels;

namespace WacUI.Views;

/// <summary>
/// The Dock: a transparent, non-activating, topmost window centred at the bottom of the primary
/// monitor, just wide enough for the fully magnified row (a small layered window renders much
/// faster). In overlap mode (default) it slides away when a window overlaps it and comes back
/// while the pointer touches the bottom edge; otherwise its strip is reserved as an AppBar.
/// Transparent pixels let clicks through.
/// </summary>
public partial class DockWindow : Window, IAutoHideSurface, IShellBar
{
    private const string PinDragFormat = "WacUI.DockPin";

    // Layout, in DIP.
    private const double BottomMargin = 6;
    private const double ShelfPadding = 6;
    private const double LabelSpace = 40;
    private const double SideMargin = 16;
    private const double ReservedGap = 4;
    private const double DragThreshold = 6;

    /// <summary>
    /// Height of the bottom-edge strip that brings the hidden Dock back, in DIP. Taller than the
    /// top bar's: the pointer does not always reach the last pixel row (VM windows, some
    /// touchpads), while the top row always maps to 0.
    /// </summary>
    private const double RevealEdgeDip = 6;

    private const int WM_ACTIVATE = 0x0006;
    private const int WM_SETTINGCHANGE = 0x001A;
    private const int WM_WINDOWPOSCHANGED = 0x0047;
    private const int WM_DISPLAYCHANGE = 0x007E;
    private const int WM_DPICHANGED = 0x02E0;
    private const nint SPI_SETWORKAREA = 0x002F;

    private static readonly Duration MagnifyDuration = new(TimeSpan.FromMilliseconds(140));

    private readonly DockViewModel _vm;
    private readonly DockSettings _settings;
    private readonly OverlapWatcher _overlap;
    private readonly LaunchpadWindow _launchpad;
    private readonly ILogger<DockWindow> _logger;
    private readonly GlassSurface _glass;
    private readonly DockPreview _preview;
    private readonly DockStackPopup _stacks;
    private nint _hwnd;
    private AppBar? _appBar;
    private AutoHideController? _autoHide;
    private DockItemsPanel? _panel;
    private bool _dockPending;
    private bool _hiddenForFullScreen;
    private int _itemCount = -1;

    // Placement, in physical pixels.
    private PixelRect _monitor;
    private PixelRect _shown;
    private PixelRect _shelf;
    private double _scale = 1;
    private MonitorDescription? _target;
    private DateTime _readyAt = DateTime.MaxValue;

    // Mouse / drag state.
    private DockItemViewModel? _pressed;
    private Point _pressPoint;
    private DockAppItemViewModel? _dragged;
    private bool _draggedWasPinned;
    private bool _dragCancelled;
    private bool _droppedInside;
    private bool _menuOpen;

    // Shown while an app bounces for a notification (overlap mode).
    private readonly System.Windows.Threading.DispatcherTimer _attentionTimer = new() { Interval = DockAppItemViewModel.AttentionDuration + TimeSpan.FromMilliseconds(400) };
    private bool _attention;

    public DockWindow(DockViewModel vm, AppSettings settings, OverlapWatcher overlap, LaunchpadWindow launchpad, BarTarget target, ShellIconProvider icons, ILogger<DockWindow> logger)
    {
        InitializeComponent();
        _vm = vm;
        _settings = settings.Dock;
        _overlap = overlap;
        _launchpad = launchpad;
        MonitorDevice = target.MonitorDevice;
        _logger = logger;
        DataContext = vm;

        ApplyLayout();
        SourceInitialized += OnSourceInitialized;
        Closed += OnClosed;
        _glass = Glass.Attach(Shelf, WindowCorners.Round);
        MouseLeave += (_, _) => _autoHide?.Evaluate();
        _preview = new DockPreview(Root, () => _settings.WindowPreviews, () => _monitor.Width / _scale, logger);
        _preview.Opened += (_, _) => HideLabel();
        _preview.Closed += (_, _) => _autoHide?.Evaluate();
        _stacks = new DockStackPopup(Root, icons, () => _scale, vm, () => _hwnd, logger);
        _stacks.Opened += (_, _) =>
        {
            HideLabel();
            _preview.Close(suppress: true);
        };
        _stacks.Closed += (_, _) => _autoHide?.Evaluate();

        ItemsHost.PreviewMouseLeftButtonDown += OnItemMouseDown;
        ItemsHost.PreviewMouseMove += OnItemMouseMove;
        ItemsHost.PreviewMouseLeftButtonUp += OnItemMouseUp;
        ItemsHost.PreviewMouseRightButtonUp += OnItemRightClick;
        ItemsHost.LostMouseCapture += (_, _) => _pressed = null;
        ItemsHost.QueryContinueDrag += OnQueryContinueDrag;

        Root.DragEnter += OnDragOver;
        Root.DragOver += OnDragOver;
        Root.DragLeave += OnDragLeave;
        Root.Drop += OnDrop;

        _vm.Items.CollectionChanged += OnItemsChanged;
        _vm.AttentionRequested += OnAttentionRequested;
        _vm.StackRefreshed += OnStackRefreshed;
        _vm.TrashChanged += OnTrashChanged;
        _attentionTimer.Tick += (_, _) =>
        {
            _attentionTimer.Stop();
            _attention = false;
            _autoHide?.Evaluate();
        };
    }

    /// <inheritdoc />
    public string? MonitorDevice { get; }

    public event EventHandler? RecreateRequested;

    private string BarName => MonitorDevice is null ? "Dock" : $"Dock {MonitorDevice}";

    /// <summary>The items panel, created by the ItemsControl once its template is applied.</summary>
    private DockItemsPanel? Panel => _panel ??= FindChild<DockItemsPanel>(ItemsHost);

    private double WindowHeightDip => BottomMargin + ShelfPadding + _vm.MagnifiedSize + LabelSpace;

    private double ReservedDip => BottomMargin + _vm.IconSize + (2 * ShelfPadding) + ReservedGap;

    private int Px(double dip) => (int)Math.Round(dip * _scale);

    private void ApplyLayout()
    {
        Shelf.Height = _vm.IconSize + (2 * ShelfPadding);
        ItemsHost.Margin = new Thickness(ShelfPadding, 0, ShelfPadding, ShelfPadding);
        DockArea.Margin = new Thickness(0, 0, 0, BottomMargin);
        DropMarker.Height = _vm.IconSize;
        DropMarker.Margin = new Thickness(0, 0, 0, BottomMargin + ShelfPadding);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(_hwnd).AddHook(WndProc);
        ShellWindowStyles.Apply(_hwnd, noActivate: true);
        _target = FindTarget();
        _scale = (_target?.Dpi ?? Monitors.GetDpi(_hwnd)) / 96.0;

        // In overlap mode the AppBar reserves nothing: it is only registered for the shell's
        // notifications (full-screen apps, taskbar moves).
        _appBar = new AppBar(_hwnd);
        _appBar.PositionChanged += (_, _) => ScheduleDock("shell position change");
        _appBar.FullScreenChanged += (_, fullScreen) => OnFullScreenChanged(fullScreen);
        _appBar.Register();
        if (_settings.AutoHide)
        {
            _autoHide = new AutoHideController(BarName, this, _overlap, _logger);
        }

        var iconPixels = IconPixels();
        if (!_vm.IsStarted)
        {
            _vm.Start(iconPixels);
        }

        _vm.RequestIconPixels(this, iconPixels);
        PlaceWindow();
        _autoHide?.Start();
        _readyAt = DateTime.UtcNow;
#if DEBUG
        // Debug: opens the first stack (--open-stack[=fan|grid|list]), its own view unless one
        // is named, its menu (--open-stack=menu), or the menu of its first items (=items[N]).
        if (_target?.IsPrimary == true
            && Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("--open-stack", StringComparison.OrdinalIgnoreCase)) is { } openStack)
        {
            // --open-stack=trash... does the same with the Recycle Bin (trash, trashgrid, trashitems2...).
            var option = openStack.Contains('=') ? openStack[(openStack.IndexOf('=') + 1)..] : string.Empty;
            var bin = option.StartsWith("trash", StringComparison.OrdinalIgnoreCase);
            option = bin ? option[5..] : option;
            StackView? view = Enum.TryParse<StackView>(option, true, out var named) ? named : null;
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            timer.Tick += async (_, _) =>
            {
                timer.Stop();
                IDockStack? stack = bin ? _vm.Trash : _vm.Stacks.FirstOrDefault();
                if (stack is null || ItemsHost.ItemContainerGenerator.ContainerFromItem(stack) is not FrameworkElement container)
                {
                    return;
                }

                if (bin)
                {
                    await _vm.RefreshTrashAsync(force: true);
                }

                if (option.Equals("menu", StringComparison.OrdinalIgnoreCase))
                {
                    OpenMenu((DockItemViewModel)stack, container);
                }
                else if (option.StartsWith("items", StringComparison.OrdinalIgnoreCase))
                {
                    // --open-stack=items[N]: a grid with its first N items (2) selected and their menu.
                    _stacks.Toggle(stack, AnchorOf(container), StackView.Grid);
                    var count = int.TryParse(option[5..], out var n) ? n : 2;
                    Dispatcher.BeginInvoke(() => _stacks.DebugMenuForFirst(count), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                }
                else
                {
                    _stacks.Toggle(stack, AnchorOf(container), view);
                }
            };
            timer.Start();
        }


        // Debug: shows the window previews of a running app (--open-preview[=part of its name]).
        if (_target?.IsPrimary == true
            && Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("--open-preview", StringComparison.OrdinalIgnoreCase)) is { } openPreview)
        {
            var name = openPreview.Contains('=') ? openPreview[(openPreview.IndexOf('=') + 1)..] : string.Empty;
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                var app = _vm.Items.OfType<DockAppItemViewModel>()
                    .FirstOrDefault(a => a.IsRunning && a.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
                if (app is not null && ItemsHost.ItemContainerGenerator.ContainerFromItem(app) is UIElement container)
                {
                    UpdatePreview(container);
                }
            };
            timer.Start();
        }

        // Debug: opens the menu of a Dock app (--open-app-menu=part of its name).
        if (_target?.IsPrimary == true
            && Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("--open-app-menu=", StringComparison.OrdinalIgnoreCase)) is { } openAppMenu)
        {
            var name = openAppMenu[(openAppMenu.IndexOf('=') + 1)..];
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                var app = _vm.Items.OfType<DockAppItemViewModel>().FirstOrDefault(a => a.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
                if (app is not null && ItemsHost.ItemContainerGenerator.ContainerFromItem(app) is FrameworkElement container)
                {
                    OpenMenu(app, container);
                }
            };
            timer.Start();
        }
#endif

        _logger.LogInformation(
            "{Bar} ready ({Size} DIP icons, magnification {Magnification}, {Mode}, {Icons} px icons, render tier {Tier})",
            BarName,
            _vm.IconSize,
            _settings.Magnification ? $"to {_vm.MagnifiedSize}" : "off",
            _settings.AutoHide ? "overlap mode" : "space reserved",
            iconPixels,
            RenderCapability.Tier >> 16);
    }

    // ----- Placement -----

    // Icons close to their drawn size: scaling 256 px sources every magnification frame is costly.
    private int IconPixels() => Math.Clamp((int)Math.Ceiling(_vm.MagnifiedSize * _scale / 16) * 16, 32, 256);

    private DockGeometry Geometry() =>
        new(_vm.SlotKinds().Select(icon => icon ? (_vm.IconSize, true) : (DockItemsPanel.DefaultSeparatorWidth, false)).ToArray(),
            _vm.IconSize, _vm.MagnifiedSize, DockItemsPanel.DefaultSpacing);

    private MonitorDescription? FindTarget() =>
        Monitors.GetAll().FirstOrDefault(m => MonitorDevice is null ? m.IsPrimary : string.Equals(m.DeviceName, MonitorDevice, StringComparison.OrdinalIgnoreCase));

    private void PlaceWindow()
    {
        _dockPending = false;
        if (_appBar is null)
        {
            return;
        }

        if (FindTarget() is not { } target)
        {
            // Monitor unplugged: ShellBarsManager closes this Dock on the display change.
            _logger.LogInformation("{Bar}: monitor gone, not placed", BarName);
            return;
        }

        _target = target;
        _monitor = target.Bounds;
        // The target monitor's DPI, not the window's: a new Dock starts on the primary monitor.
        _scale = target.Dpi / 96.0;
        _vm.RequestIconPixels(this, IconPixels());
        var geometry = Geometry();
        var width = Px(geometry.MaxWidth() + (2 * ShelfPadding) + (2 * SideMargin));
        var height = Px(WindowHeightDip);
        var bottom = _autoHide is null
            ? _appBar.ReserveBottom(_monitor, Px(ReservedDip)).Bottom
            : target.WorkArea.Bottom;

        var left = _monitor.Left + ((_monitor.Width - width) / 2);
        var shown = new PixelRect(left, bottom - height, left + width, bottom);
        var shelfWidth = Px(geometry.RestingWidth + (2 * ShelfPadding));
        var shelfLeft = _monitor.Left + ((_monitor.Width - shelfWidth) / 2);
        _shelf = new PixelRect(shelfLeft, bottom - Px(BottomMargin + _vm.IconSize + (2 * ShelfPadding)), shelfLeft + shelfWidth, bottom - Px(BottomMargin));

        var changed = shown != _shown;
        _shown = shown;
        if (_autoHide is null)
        {
            ShellWindowStyles.PlaceTopmost(_hwnd, shown);
        }
        else
        {
            _autoHide.Reapply();
            _autoHide.Evaluate();
        }

        if (changed)
        {
            _logger.LogInformation("{Bar} placed at {Rect}, shelf {Shelf} ({Dpi} DPI)", BarName, shown, _shelf, _target.Dpi);
        }
    }

    private void ScheduleDock(string reason)
    {
        if (_dockPending)
        {
            return;
        }

        _dockPending = true;
        _logger.LogDebug("Dock re-placement scheduled ({Reason})", reason);
        Dispatcher.BeginInvoke(PlaceWindow, System.Windows.Threading.DispatcherPriority.Background);
    }

    // The window is as wide as the content: resize when items come or go.
    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_vm.Items.Count != _itemCount)
        {
            _itemCount = _vm.Items.Count;
            ScheduleDock("items changed");
        }
    }

    private void OnFullScreenChanged(bool fullScreen)
    {
        if (fullScreen)
        {
            var cls = WindowInfo.GetClassName(WindowInfo.GetForegroundWindow());
            if (cls is "Progman" or "WorkerW")
            {
                return;
            }

            _hiddenForFullScreen = true;
            _autoHide?.Suspend(true);
            Hide();
            _logger.LogInformation("Full-screen app detected ({Class}): Dock hidden", cls);
        }
        else if (_hiddenForFullScreen)
        {
            _hiddenForFullScreen = false;
            Show();
            _autoHide?.Suspend(false);
            ScheduleDock("full-screen app closed");
            _logger.LogInformation("Full-screen app closed: Dock shown");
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
            // Explorer restarted: the new shell has forgotten our AppBar.
            _appBar?.Reregister();
            ScheduleDock("Explorer restarted");
            return 0;
        }

        switch (msg)
        {
            case WM_ACTIVATE:
                _appBar?.NotifyActivated();
                break;
            case WM_WINDOWPOSCHANGED:
                // Only a space-reserving Dock talks position with the shell (not every slide frame).
                if (_autoHide is null)
                {
                    _appBar?.NotifyWindowPosChanged();
                }

                break;
            case WM_SETTINGCHANGE when wParam == SPI_SETWORKAREA:
                ScheduleDock("work area change");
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
        }

        return 0;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _preview.Close();
        _stacks.Close();
        _glass.Dispose();
        _vm.Items.CollectionChanged -= OnItemsChanged;
        _vm.AttentionRequested -= OnAttentionRequested;
        _vm.StackRefreshed -= OnStackRefreshed;
        _vm.TrashChanged -= OnTrashChanged;
        _attentionTimer.Stop();
        _vm.ReleaseIconPixels(this);
        _autoHide?.Stop();
        _appBar?.Unregister();
        _logger.LogInformation("{Bar} closed, AppBar space released", BarName);
    }

    // ----- Overlap mode (IAutoHideSurface) -----

    /// <summary>The shelf down to the bottom of the window: windows overlapping it hide the Dock.</summary>
    PixelRect IAutoHideSurface.CoverZone => new(_shelf.Left, _shelf.Top, _shelf.Right, _shown.Bottom);

    /// <summary>The (magnified) icons and everything below them, down to the screen edge.</summary>
    PixelRect IAutoHideSurface.KeepZone => KeepZone;

    PixelRect IAutoHideSurface.EdgeZone => new(_shown.Left, _monitor.Bottom - Math.Max(2, Px(RevealEdgeDip)), _shown.Right, _monitor.Bottom);

    bool IAutoHideSurface.IsBusy => _dragged is not null || _menuOpen || _preview.IsOpen || _stacks.IsOpen || _attention;

    // A stack's folder changed: its contents follow if it is open.
    private void OnStackRefreshed(object? sender, IDockStack stack) => _stacks.Refresh(stack);

    // Items entered or left the Recycle Bin: read it again if it is open here.
    private void OnTrashChanged(object? sender, EventArgs e)
    {
        if (ReferenceEquals(_stacks.Stack, _vm.Trash))
        {
            _ = _vm.RefreshTrashAsync();
        }
    }

    // A notification came from an app of this Dock: show the Dock while it bounces.
    private void OnAttentionRequested(object? sender, DockAppItemViewModel app)
    {
        _attention = true;
        _attentionTimer.Stop();
        _attentionTimer.Start();
        _autoHide?.Evaluate();
    }

    void IAutoHideSurface.ApplyHideProgress(double progress) =>
        ShellWindowStyles.PlaceTopmost(_hwnd, _shown.Offset(0, (int)Math.Round(progress * (_monitor.Bottom - _shown.Top))));

    private PixelRect KeepZone =>
        new(_shown.Left, _shelf.Top - Px(_vm.MagnifiedSize - _vm.IconSize + 8), _shown.Right, _monitor.Bottom);

    /// <summary>Dropping a dragged icon outside this area removes it from the Dock.</summary>
    private PixelRect DragZone => new(_shown.Left, _shown.Top, _shown.Right, _monitor.Bottom);

    // ----- Magnification and label -----

    private void OnDockMouseEnter(object sender, MouseEventArgs e) => Magnify(1);

    private void OnDockMouseLeave(object sender, MouseEventArgs e)
    {
        Magnify(0);
        HideLabel();
        _preview.Leave();
    }

    private void OnDockMouseMove(object sender, MouseEventArgs e)
    {
        if (Panel is null || _dragged is not null)
        {
            return;
        }

        Panel.PointerX = e.GetPosition(Panel).X - (Panel.ActualWidth / 2);
        UpdateLabel(e.OriginalSource as DependencyObject);
        UpdatePreview(e.OriginalSource as DependencyObject);
    }

    /// <summary>Window previews of the running app under the pointer, above the magnified icons.</summary>
    private void UpdatePreview(DependencyObject? source)
    {
        if (_menuOpen || _pressed is not null || _stacks.IsOpen)
        {
            return;
        }

        var (item, container) = ItemAt(source);
        _preview.Hover(item, container is null ? default : AnchorOf(container));
    }

    /// <summary>Where a card about an item ends: centred on it, just above the magnified icons.</summary>
    private Point AnchorOf(FrameworkElement container)
    {
        var center = container.TranslatePoint(new Point(container.ActualWidth / 2, 0), Root).X;
        var shelfTop = Shelf.TranslatePoint(new Point(0, 0), Root).Y;
        return new Point(center, shelfTop - (_vm.MagnifiedSize - _vm.IconSize));
    }

    private void Magnify(double to)
    {
        if (Panel is null)
        {
            return;
        }

        var animation = new DoubleAnimation(to, MagnifyDuration) { EasingFunction = new QuadraticEase() };
        if (to == 0)
        {
            animation.Completed += (_, _) =>
            {
                if (!DockArea.IsMouseOver)
                {
                    Panel.PointerX = double.NaN;
                }
            };
        }

        Panel.BeginAnimation(DockItemsPanel.IntensityProperty, animation);
    }

    private void UpdateLabel(DependencyObject? source)
    {
        var (item, container) = ItemAt(source);
        if (item is null or DockSeparatorViewModel || container is null || _preview.IsOpen || _stacks.IsOpen)
        {
            HideLabel();
            return;
        }

        LabelText.Text = item.Name;
        Label.Visibility = Visibility.Visible;
        Root.UpdateLayout();

        var topLeft = container.TranslatePoint(new Point(0, 0), Root);
        var x = topLeft.X + (container.ActualWidth / 2) - (Label.ActualWidth / 2);
        LabelOffset.X = Math.Clamp(x, 0, Math.Max(0, Root.ActualWidth - Label.ActualWidth));
        LabelOffset.Y = Math.Max(0, topLeft.Y - Label.ActualHeight - 6);
    }

    private void HideLabel() => Label.Visibility = Visibility.Collapsed;

    // ----- Clicks and menus -----

    private void OnItemMouseDown(object sender, MouseButtonEventArgs e)
    {
        _pressed = ItemAt(e.OriginalSource as DependencyObject).Item;
        _pressPoint = e.GetPosition(this);
        _preview.Close(suppress: true);
        if (_pressed is DockAppItemViewModel)
        {
            // Keep the moves coming when the pointer leaves the icon (transparent pixels let the
            // mouse through to the window below): a quick drag would otherwise be missed.
            Mouse.Capture(ItemsHost, CaptureMode.SubTree);
        }
    }

    private void OnItemMouseMove(object sender, MouseEventArgs e)
    {
        if (_pressed is DockAppItemViewModel app && e.LeftButton == MouseButtonState.Pressed
            && (e.GetPosition(this) - _pressPoint).Length > DragThreshold)
        {
            _pressed = null;
            ItemsHost.ReleaseMouseCapture();
            DragApp(app);
        }
    }

    private void OnItemMouseUp(object sender, MouseButtonEventArgs e)
    {
        var pressed = _pressed;
        var (item, container) = ItemAt(ItemsHost.InputHitTest(e.GetPosition(ItemsHost)) as DependencyObject);
        _pressed = null;
        ItemsHost.ReleaseMouseCapture();
        if (item is null || !ReferenceEquals(item, pressed))
        {
            return;
        }

        HideLabel();
        switch (item)
        {
            case DockAppItemViewModel app:
                _vm.Click(app);
                break;
            case DockTrashItemViewModel trash when container is not null:
                _ = ToggleTrashAsync(trash, container);
                break;
            case DockStackItemViewModel stack when container is not null:
                _stacks.Toggle(stack, AnchorOf(container));
                break;
            case DockLaunchpadItemViewModel:
                if (_target is not null)
                {
                    _launchpad.Toggle(_target, _shelf.Top);
                }
                break;
        }
    }

    private void OnItemRightClick(object sender, MouseButtonEventArgs e)
    {
        var (item, container) = ItemAt(e.OriginalSource as DependencyObject);
        if (item is not null && container is not null && OpenMenu(item, container))
        {
            e.Handled = true;
        }
    }

    private bool OpenMenu(DockItemViewModel item, FrameworkElement container)
    {
        var menu = item switch
        {
            DockAppItemViewModel app => AppMenu(app),
            DockTrashItemViewModel trash => TrashMenu(trash),
            DockStackItemViewModel stack => StackMenu(stack),
            _ => null,
        };

        if (menu is null)
        {
            return false;
        }

        HideLabel();
        _preview.Close(suppress: true);
        _stacks.Close();
        menu.PlacementTarget = container;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
        menu.VerticalOffset = -6;
        // The Dock never activates, so a menu opened from it cannot capture the mouse and is
        // never told about clicks elsewhere. Bring the Dock to the foreground first (Windows
        // allows it right after the click on WacUI), then open the menu: it captures the mouse
        // as usual, so clicking outside closes it, and the keyboard works. Activating after
        // opening would steal the menu's capture and close it at once.
        var previous = WindowInfo.GetForegroundWindow();
        var activated = WindowInfo.TryActivate(_hwnd);
        var openedAt = Environment.TickCount64;
        menu.Closed += (_, _) =>
        {
            _menuOpen = false;
            _logger.LogDebug("Dock menu closed after {Ms} ms", Environment.TickCount64 - openedAt);

            // Closed with Esc or a menu action: hand the keyboard back to the app that had it.
            if (WindowInfo.GetForegroundWindow() == _hwnd && previous != 0 && TopLevelWindows.Exists(previous))
            {
                WindowInfo.TryActivate(previous);
            }

            _autoHide?.Evaluate();
        };
        menu.Opened += (_, _) => Motion.Appear(menu, Motion.Slide); // rises from the Dock
        _menuOpen = true;
        menu.IsOpen = true;
        _logger.LogDebug("Dock menu opened for {Name} (Dock activated: {Activated})", item.Name, activated);
        return true;
    }

    private ContextMenu AppMenu(DockAppItemViewModel app)
    {
        var menu = ShellMenus.Create(app.Name);
        menu.Items.Add(ShellMenus.Entry(app.IsRunning ? "Nouvelle fenêtre" : "Ouvrir", () => _vm.NewWindow(app)));
        if (app.IsPinned)
        {
            menu.Items.Add(ShellMenus.Entry("Retirer du Dock", () => _vm.Unpin(app)));
        }
        else if (app.IsRunning)
        {
            menu.Items.Add(ShellMenus.Entry("Garder dans le Dock", () => _vm.Pin(app)));
        }

        if (app.IsRunning)
        {
            var count = app.Running?.Windows.Count ?? 0;
            menu.Items.Add(new Separator());
            menu.Items.Add(ShellMenus.Entry(count > 1 ? $"Fermer les {count} fenêtres" : "Fermer la fenêtre", () => _vm.CloseWindows(app)));
            // Only when turned on in Windows (Settings › System › For developers), as on the
            // taskbar, and never for File Explorer (the shell) or what WacUI cannot end.
            if (EndTask.IsEnabledInWindows() && _vm.EndTaskTargets(app).Count > 0)
            {
                menu.Items.Add(ShellMenus.Entry("Fin de tâche", () => _vm.EndTaskOf(app)));
            }
        }

        return menu;
    }

    /// <summary>
    /// Opens the Recycle Bin's stack, or closes it. The bin is read first when items entered
    /// or left it since the last time (Windows reports no item counts cheaply).
    /// </summary>
    private async Task ToggleTrashAsync(DockTrashItemViewModel trash, FrameworkElement container)
    {
        if (ReferenceEquals(_stacks.Stack, trash))
        {
            _stacks.Close();
            return;
        }

        var anchor = AnchorOf(container);
        await _vm.RefreshTrashAsync();
        _stacks.Toggle(trash, anchor);
    }

    /// <summary>The Recycle Bin's options, like a stack's: sort, display, view, then open and empty.</summary>
    private ContextMenu TrashMenu(DockTrashItemViewModel trash)
    {
        var current = trash.Stack;
        var menu = ShellMenus.Create(trash.Name);
        menu.Items.Add(ShellMenus.Section("Trier par"));
        foreach (var (sort, label) in new[] { (StackSort.DateAdded, "Date de suppression"), (StackSort.Name, "Nom"), (StackSort.Kind, "Type") })
        {
            menu.Items.Add(ShellMenus.Check(label, current.Sort == sort, () => _vm.UpdateTrashStack(current with { Sort = sort })));
        }

        menu.Items.Add(new Separator());
        menu.Items.Add(ShellMenus.Section("Afficher comme"));
        foreach (var (display, label) in new[] { (StackDisplay.Stack, "Pile"), (StackDisplay.Folder, "Icône") })
        {
            menu.Items.Add(ShellMenus.Check(label, current.Display == display, () => _vm.UpdateTrashStack(current with { Display = display })));
        }

        menu.Items.Add(new Separator());
        menu.Items.Add(ShellMenus.Section("Présentation"));
        foreach (var (view, label) in new[] { (StackView.Automatic, "Automatique"), (StackView.Fan, "Éventail"), (StackView.Grid, "Grille"), (StackView.List, "Liste") })
        {
            menu.Items.Add(ShellMenus.Check(label, current.View == view, () => _vm.UpdateTrashStack(current with { View = view })));
        }

        menu.Items.Add(new Separator());
        menu.Items.Add(ShellMenus.IndentedEntry("Ouvrir la Corbeille", _vm.OpenTrash));
        var empty = ShellMenus.IndentedEntry("Vider la corbeille…", () => _vm.EmptyTrash(_hwnd));
        empty.IsEnabled = !trash.IsEmpty;
        menu.Items.Add(empty);
        return menu;
    }

    /// <summary>A stack's options, flat with titled groups as on macOS: sort, display, view.</summary>
    private ContextMenu StackMenu(DockStackItemViewModel stack)
    {
        var current = stack.Stack;
        var menu = ShellMenus.Create(stack.Name);
        void Group<T>(string title, T selected, Func<T, DockStack> apply, params (T Value, string Label)[] options)
            where T : struct, Enum
        {
            menu.Items.Add(ShellMenus.Section(title));
            foreach (var (value, label) in options)
            {
                menu.Items.Add(ShellMenus.Check(label, value.Equals(selected), () => _vm.UpdateStack(stack, apply(value))));
            }

            menu.Items.Add(new Separator());
        }

        Group("Trier par", current.Sort, sort => stack.Stack with { Sort = sort },
            (StackSort.DateAdded, "Date d'ajout"),
            (StackSort.DateModified, "Date de modification"),
            (StackSort.Name, "Nom"),
            (StackSort.Kind, "Type"));
        Group("Afficher comme", current.Display, display => stack.Stack with { Display = display },
            (StackDisplay.Stack, "Pile"),
            (StackDisplay.Folder, "Dossier"));
        Group("Présentation", current.View, view => stack.Stack with { View = view },
            (StackView.Automatic, "Automatique"),
            (StackView.Fan, "Éventail"),
            (StackView.Grid, "Grille"),
            (StackView.List, "Liste"));
        menu.Items.Add(ShellMenus.IndentedEntry($"Ouvrir « {stack.Name} »", () => _vm.OpenStackFolder(stack)));
        menu.Items.Add(ShellMenus.IndentedEntry("Retirer du Dock", () => _vm.RemoveStack(stack)));
        return menu;
    }

    // ----- Drag and drop -----

    /// <summary>
    /// Drags an app icon, pinned or only running: the Dock reorders live, and dropping it on
    /// the Dock keeps it there at that place. Dropping a pinned icon away from the Dock removes
    /// it (a running app then stays as a running item); Esc puts everything back. The outcome
    /// is decided from where the pointer is at the end, not from enter/leave events.
    /// </summary>
    private void DragApp(DockAppItemViewModel app)
    {
        var original = _vm.PinsSnapshot();
        _dragged = app;
        _draggedWasPinned = app.IsPinned;
        _dragCancelled = false;
        _droppedInside = false;
        HideLabel();
        Magnify(0);

        if (!_draggedWasPinned)
        {
            // Provisional pin, saved only if the icon is dropped on the Dock.
            _vm.Pin(app, _vm.PinCount, save: false);
        }

        // Gaps between icons must count as "on the Dock" while dragging.
        DockArea.Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        try
        {
            DragDrop.DoDragDrop(ItemsHost, new DataObject(PinDragFormat, app.Name), DragDropEffects.Move);
        }
        finally
        {
            DockArea.Background = null;
            _dragged = null;
            app.IsDraggedOff = false;
            DropMarker.Visibility = Visibility.Collapsed;
        }

        var (x, y) = WindowInfo.GetCursorPosition();
        var off = !_droppedInside && !DragZone.Contains(x, y);
        if (_dragCancelled)
        {
            _vm.RestorePins(original);
            _logger.LogInformation("Dock drag cancelled");
        }
        else if (off)
        {
            if (_draggedWasPinned)
            {
                _vm.RemoveDraggedPin(app, original);
            }
            else
            {
                _vm.RestorePins(original);
            }
        }
        else
        {
            _vm.SavePins();
        }

        _autoHide?.Evaluate();
    }

    private void OnQueryContinueDrag(object sender, QueryContinueDragEventArgs e)
    {
        if (e.EscapePressed)
        {
            _dragCancelled = true;
            e.Action = DragAction.Cancel;
            return;
        }

        if (_dragged is { } app)
        {
            // Dimmed while dropping it would remove it.
            var (x, y) = WindowInfo.GetCursorPosition();
            app.IsDraggedOff = _draggedWasPinned && !DragZone.Contains(x, y);
        }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        DropMarker.Visibility = Visibility.Collapsed;
        if (Panel is null)
        {
            return;
        }

        var slot = Panel.SlotAt(e.GetPosition(Panel).X);
        if (e.Data.GetDataPresent(PinDragFormat) && _dragged is not null)
        {
            var from = _vm.PinIndex(_dragged);
            var to = Math.Clamp(slot - _vm.FirstPinSlot, 0, _vm.PinCount - 1);
            if (from >= 0 && from != to)
            {
                _vm.MovePin(from, to);
            }

            e.Effects = DragDropEffects.Move;
            return;
        }

        if (!e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetData(DataFormats.FileDrop) is not string[] files)
        {
            return;
        }

        var target = ItemAt(e.OriginalSource as DependencyObject).Item;
        if (target is DockTrashItemViewModel)
        {
            e.Effects = DragDropEffects.Move;
        }
        else if (target is DockStackItemViewModel stack)
        {
            e.Effects = StackDropEffect(stack, files, e.KeyStates);
        }
        else if (files.Any(IsPinnable))
        {
            e.Effects = DragDropEffects.Link;
            ShowDropMarker(Math.Clamp(slot - _vm.FirstPinSlot, 0, _vm.PinCount) + _vm.FirstPinSlot);
        }
        else if (files.Any(Directory.Exists))
        {
            // A folder becomes a stack.
            e.Effects = DragDropEffects.Link;
        }
    }

    /// <summary>Files dropped on a stack are moved or copied into its folder, as File Explorer would.</summary>
    private static DragDropEffects StackDropEffect(DockStackItemViewModel stack, string[] files, DragDropKeyStates keys)
    {
        var folder = stack.Stack.Path;
        if (!Directory.Exists(folder) || files.Length == 0)
        {
            return DragDropEffects.None;
        }

        return DockStacks.DropMoves(files[0], folder, keys.HasFlag(DragDropKeyStates.ControlKey), keys.HasFlag(DragDropKeyStates.ShiftKey))
            ? DragDropEffects.Move
            : DragDropEffects.Copy;
    }

    private void OnDragLeave(object sender, DragEventArgs e) => DropMarker.Visibility = Visibility.Collapsed;

    private void OnDrop(object sender, DragEventArgs e)
    {
        DropMarker.Visibility = Visibility.Collapsed;
        e.Handled = true;
        if (e.Data.GetDataPresent(PinDragFormat))
        {
            _droppedInside = true;
            return;
        }

        if (Panel is null || e.Data.GetData(DataFormats.FileDrop) is not string[] files)
        {
            return;
        }

        var target = ItemAt(e.OriginalSource as DependencyObject).Item;
        if (target is DockTrashItemViewModel)
        {
            _vm.Recycle(files);
            return;
        }

        if (target is DockStackItemViewModel stack)
        {
            if (StackDropEffect(stack, files, e.KeyStates) != DragDropEffects.None)
            {
                // After the drop returns: the app the files come from is not held during the copy.
                var ctrl = e.KeyStates.HasFlag(DragDropKeyStates.ControlKey);
                var shift = e.KeyStates.HasFlag(DragDropKeyStates.ShiftKey);
                Dispatcher.BeginInvoke(() => _vm.DropIntoStack(stack, files, ctrl, shift));
            }

            return;
        }

        foreach (var folder in files.Where(Directory.Exists))
        {
            _vm.AddStack(folder);
        }

        var index = Math.Clamp(Panel.SlotAt(e.GetPosition(Panel).X) - _vm.FirstPinSlot, 0, _vm.PinCount);
        foreach (var file in files.Where(IsPinnable))
        {
            if (_vm.PinFile(file, index))
            {
                index++;
            }
        }
    }

    private void ShowDropMarker(int slot)
    {
        if (Panel is null || Panel.Children.Count == 0)
        {
            return;
        }

        var child = Panel.Children[Math.Min(slot, Panel.Children.Count - 1)] as FrameworkElement;
        if (child is null)
        {
            return;
        }

        var left = child.TranslatePoint(new Point(0, 0), Root).X;
        DropMarkerOffset.X = left - (Panel.Spacing / 2) - (DropMarker.Width / 2);
        DropMarker.Visibility = Visibility.Visible;
    }

    private static bool IsPinnable(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".exe" or ".lnk";

    // ----- Helpers -----

    /// <summary>Dock item under a visual element, with its container in the panel.</summary>
    private (DockItemViewModel? Item, FrameworkElement? Container) ItemAt(DependencyObject? element)
    {
        while (element is not null and not Window)
        {
            if (element is ContentPresenter { Content: DockItemViewModel item } presenter
                && VisualTreeHelper.GetParent(presenter) is DockItemsPanel)
            {
                return (item, presenter);
            }

            element = element is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(element)
                : LogicalTreeHelper.GetParent(element);
        }

        return (null, null);
    }

    private static T? FindChild<T>(DependencyObject parent)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found)
            {
                return found;
            }

            if (FindChild<T>(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }
}
