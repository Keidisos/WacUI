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
using WacUI.Interop;
using WacUI.ViewModels;

namespace WacUI.Views;

/// <summary>
/// The Dock: a transparent, non-activating, topmost window along the bottom of the primary
/// monitor. Only the shelf strip is reserved as an AppBar; the window is taller so magnified
/// icons and labels can overflow above it. Transparent pixels let clicks through.
/// </summary>
public partial class DockWindow : Window
{
    private const string PinDragFormat = "WacUI.DockPin";

    // Layout, in DIP.
    private const double BottomMargin = 6;
    private const double ShelfPadding = 6;
    private const double LabelSpace = 44;
    private const double ReservedGap = 4;
    private const double DragThreshold = 6;

    private const int WM_ACTIVATE = 0x0006;
    private const int WM_WINDOWPOSCHANGED = 0x0047;
    private const int WM_DISPLAYCHANGE = 0x007E;
    private const int WM_DPICHANGED = 0x02E0;

    private static readonly Duration MagnifyDuration = new(TimeSpan.FromMilliseconds(160));

    private readonly DockViewModel _vm;
    private readonly ILogger<DockWindow> _logger;
    private nint _hwnd;
    private AppBar? _appBar;
    private DockItemsPanel? _panel;
    private bool _dockPending;
    private bool _hiddenForFullScreen;
    private PixelRect _lastRect;

    // Mouse / drag state.
    private DockItemViewModel? _pressed;
    private Point _pressPoint;
    private DockAppItemViewModel? _dragged;
    private bool _dragCancelled;
    private bool _droppedInside;
    private bool _dragOutside;

    public DockWindow(DockViewModel vm, ILogger<DockWindow> logger)
    {
        InitializeComponent();
        _vm = vm;
        _logger = logger;
        DataContext = vm;

        ApplyLayout();
        SourceInitialized += OnSourceInitialized;
        Closed += OnClosed;

        ItemsHost.PreviewMouseLeftButtonDown += OnItemMouseDown;
        ItemsHost.PreviewMouseMove += OnItemMouseMove;
        ItemsHost.PreviewMouseLeftButtonUp += OnItemMouseUp;
        ItemsHost.PreviewMouseRightButtonUp += OnItemRightClick;
        ItemsHost.QueryContinueDrag += OnQueryContinueDrag;

        Root.DragEnter += OnDragOver;
        Root.DragOver += OnDragOver;
        Root.DragLeave += OnDragLeave;
        Root.Drop += OnDrop;
    }

    /// <summary>The items panel, created by the ItemsControl once its template is applied.</summary>
    private DockItemsPanel? Panel => _panel ??= FindChild<DockItemsPanel>(ItemsHost);

    private double WindowHeightDip => BottomMargin + ShelfPadding + _vm.MagnifiedSize + LabelSpace;

    private double ReservedDip => BottomMargin + _vm.IconSize + (2 * ShelfPadding) + ReservedGap;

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

        _appBar = new AppBar(_hwnd);
        _appBar.PositionChanged += (_, _) => ScheduleDock("shell position change");
        _appBar.FullScreenChanged += (_, fullScreen) => OnFullScreenChanged(fullScreen);
        _appBar.Register();
        PlaceWindow();

        _vm.Start();
        _logger.LogInformation("Dock ready ({Size} DIP icons, magnification {Magnification})",
            _vm.IconSize, _vm.Settings.Magnification ? $"to {_vm.MagnifiedSize}" : "off");
    }

    // ----- Placement -----

    private void PlaceWindow()
    {
        _dockPending = false;
        if (_appBar is null)
        {
            return;
        }

        var monitor = Monitors.GetPrimaryBounds();
        var scale = Monitors.GetDpi(_hwnd) / 96.0;
        var reserved = _appBar.ReserveBottom(monitor, (int)Math.Round(ReservedDip * scale));
        var height = (int)Math.Round(WindowHeightDip * scale);
        var rect = new PixelRect(monitor.Left, reserved.Bottom - height, monitor.Right, reserved.Bottom);
        ShellWindowStyles.PlaceTopmost(_hwnd, rect);
        if (rect != _lastRect)
        {
            _lastRect = rect;
            _logger.LogInformation("Dock placed at {Rect}, reserved {Reserved}", rect, reserved);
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
            Hide();
            _logger.LogInformation("Full-screen app detected ({Class}): Dock hidden", cls);
        }
        else if (_hiddenForFullScreen)
        {
            _hiddenForFullScreen = false;
            Show();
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

        switch (msg)
        {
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
        }

        return 0;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _appBar?.Unregister();
        _logger.LogInformation("Dock closed, AppBar space released");
    }

    // ----- Magnification and label -----

    private void OnDockMouseEnter(object sender, MouseEventArgs e) => Magnify(1);

    private void OnDockMouseLeave(object sender, MouseEventArgs e)
    {
        Magnify(0);
        HideLabel();
    }

    private void OnDockMouseMove(object sender, MouseEventArgs e)
    {
        if (Panel is null || _dragged is not null)
        {
            return;
        }

        Panel.PointerX = e.GetPosition(Panel).X - (Panel.ActualWidth / 2);
        UpdateLabel(e.OriginalSource as DependencyObject);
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
        if (item is null or DockSeparatorViewModel || container is null)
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
        LabelOffset.Y = Math.Max(0, topLeft.Y - Label.ActualHeight - 8);
    }

    private void HideLabel() => Label.Visibility = Visibility.Collapsed;

    // ----- Clicks and menus -----

    private void OnItemMouseDown(object sender, MouseButtonEventArgs e)
    {
        _pressed = ItemAt(e.OriginalSource as DependencyObject).Item;
        _pressPoint = e.GetPosition(this);
    }

    private void OnItemMouseMove(object sender, MouseEventArgs e)
    {
        if (_pressed is DockAppItemViewModel { IsPinned: true } app && e.LeftButton == MouseButtonState.Pressed
            && (e.GetPosition(this) - _pressPoint).Length > DragThreshold)
        {
            _pressed = null;
            DragPin(app);
        }
    }

    private void OnItemMouseUp(object sender, MouseButtonEventArgs e)
    {
        var item = ItemAt(e.OriginalSource as DependencyObject).Item;
        if (item is not null && ReferenceEquals(item, _pressed))
        {
            HideLabel();
            switch (item)
            {
                case DockAppItemViewModel app:
                    _vm.Click(app);
                    break;
                case DockTrashItemViewModel:
                    _vm.OpenTrash();
                    break;
            }
        }

        _pressed = null;
    }

    private void OnItemRightClick(object sender, MouseButtonEventArgs e)
    {
        var (item, container) = ItemAt(e.OriginalSource as DependencyObject);
        var menu = item switch
        {
            DockAppItemViewModel app => AppMenu(app),
            DockTrashItemViewModel trash => TrashMenu(trash),
            _ => null,
        };

        if (menu is null || container is null)
        {
            return;
        }

        HideLabel();
        menu.PlacementTarget = container;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
        menu.VerticalOffset = -6;
        menu.IsOpen = true;
        e.Handled = true;
    }

    private ContextMenu AppMenu(DockAppItemViewModel app)
    {
        var menu = NewMenu(app.Name);
        menu.Items.Add(Entry(app.IsRunning ? "Nouvelle fenêtre" : "Ouvrir", () => _vm.NewWindow(app)));
        if (app.IsPinned)
        {
            menu.Items.Add(Entry("Retirer du Dock", () => _vm.Unpin(app)));
        }
        else if (app.IsRunning)
        {
            menu.Items.Add(Entry("Garder dans le Dock", () => _vm.Pin(app)));
        }

        if (app.IsRunning)
        {
            var count = app.Running?.Windows.Count ?? 0;
            menu.Items.Add(new Separator());
            menu.Items.Add(Entry(count > 1 ? $"Fermer les {count} fenêtres" : "Fermer la fenêtre", () => _vm.CloseWindows(app)));
        }

        return menu;
    }

    private ContextMenu TrashMenu(DockTrashItemViewModel trash)
    {
        var menu = NewMenu(trash.Name);
        menu.Items.Add(Entry("Ouvrir", _vm.OpenTrash));
        var empty = Entry("Vider la corbeille…", () => _vm.EmptyTrash(_hwnd));
        empty.IsEnabled = !trash.IsEmpty;
        menu.Items.Add(empty);
        return menu;
    }

    private static ContextMenu NewMenu(string title)
    {
        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Header = title, IsEnabled = false, FontWeight = FontWeights.SemiBold });
        menu.Items.Add(new Separator());
        return menu;
    }

    private static MenuItem Entry(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }

    // ----- Drag and drop -----

    /// <summary>
    /// Drags a pinned icon: the Dock reorders live; dropping it off the Dock removes it
    /// (a running app then stays as a running item); Esc puts everything back.
    /// </summary>
    private void DragPin(DockAppItemViewModel app)
    {
        var original = _vm.PinsSnapshot();
        _dragged = app;
        _dragCancelled = false;
        _droppedInside = false;
        _dragOutside = false;
        HideLabel();
        Magnify(0);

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
            DropMarker.Visibility = Visibility.Collapsed;
        }

        if (_dragCancelled)
        {
            _vm.RestorePins(original);
            _logger.LogInformation("Dock drag cancelled");
        }
        else if (!_droppedInside && _dragOutside)
        {
            _vm.Unpin(app);
        }
        else
        {
            _vm.SavePins();
        }
    }

    private void OnQueryContinueDrag(object sender, QueryContinueDragEventArgs e)
    {
        if (e.EscapePressed)
        {
            _dragCancelled = true;
            e.Action = DragAction.Cancel;
        }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        _dragOutside = false;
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
            var to = Math.Clamp(slot, 0, _vm.PinCount - 1);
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

        if (ItemAt(e.OriginalSource as DependencyObject).Item is DockTrashItemViewModel)
        {
            e.Effects = DragDropEffects.Move;
        }
        else if (files.Any(IsPinnable))
        {
            e.Effects = DragDropEffects.Link;
            ShowDropMarker(Math.Clamp(slot, 0, _vm.PinCount));
        }
    }

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        _dragOutside = true;
        DropMarker.Visibility = Visibility.Collapsed;
    }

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

        if (ItemAt(e.OriginalSource as DependencyObject).Item is DockTrashItemViewModel)
        {
            _vm.Recycle(files);
            return;
        }

        var index = Math.Clamp(Panel.SlotAt(e.GetPosition(Panel).X), 0, _vm.PinCount);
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
