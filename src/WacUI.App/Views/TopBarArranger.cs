using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WacUI.Core.TopBar;
using WacUI.Services;

namespace WacUI.Views;

/// <summary>
/// Puts the top bar items in its three zones (left, centre of the screen, right) as the shared
/// layout says, and lets the user rearrange them by dragging, like the macOS menu bar:
/// press, move a few pixels, drop where the accent caret shows. A notification-area icon can
/// be dragged from the chevron list into the bar (pinned); any item but the WacUI menu dragged down
/// out of the bar leaves it (a pin goes back to the list, a built-in item is hidden).
/// </summary>
internal sealed class TopBarArranger : IDisposable
{
    private const double DragThreshold = 5;

    /// <summary>Distance below the bar at which a dragged item is taken off it, in DIP.</summary>
    private const double TakeOffDistance = 14;

    private const double CaretHeight = 18;

    private readonly Grid _root;
    private readonly FrameworkElement _caret;
    private readonly IReadOnlyList<(TopBarZone Zone, Border Frame, Panel Panel)> _zones;
    private readonly IReadOnlyDictionary<string, FrameworkElement> _builtIn;
    private readonly Func<FrameworkElement> _createPin;
    private readonly TopBarLayoutService _layouts;
    private readonly NotificationAreaService _tray;
    private readonly Dictionary<string, FrameworkElement> _pins = [];
    private readonly Dictionary<FrameworkElement, string> _ids = [];

    private FrameworkElement? _pressed;
    private Point _pressPoint;
    private string? _dragId;
    private FrameworkElement? _dragElement;
    private bool _external;
    private (TopBarZone Zone, int Index)? _target;
    private bool _takeOff;

    public TopBarArranger(
        Grid root,
        FrameworkElement caret,
        IReadOnlyList<(TopBarZone Zone, Border Frame, Panel Panel)> zones,
        IReadOnlyDictionary<string, FrameworkElement> builtIn,
        Func<FrameworkElement> createPin,
        TopBarLayoutService layouts,
        NotificationAreaService tray)
    {
        _root = root;
        _caret = caret;
        _zones = zones;
        _builtIn = builtIn;
        _createPin = createPin;
        _layouts = layouts;
        _tray = tray;
        foreach (var (id, element) in builtIn)
        {
            _ids[element] = id;
        }

        root.PreviewMouseLeftButtonDown += OnPreviewMouseDown;
        root.PreviewMouseMove += OnPreviewMouseMove;
        root.PreviewMouseLeftButtonUp += OnPreviewMouseUp;
        root.LostMouseCapture += OnLostMouseCapture;
        layouts.Changed += OnLayoutChanged;
        tray.Icons.CollectionChanged += OnTrayIconsChanged;
    }

    /// <summary>An item is being dragged: the bar must stay on screen.</summary>
    public bool IsDragging => _dragId is not null;

    public void Dispose()
    {
        _layouts.Changed -= OnLayoutChanged;
        _tray.Icons.CollectionChanged -= OnTrayIconsChanged;
    }

    /// <summary>Places every item where the layout says.</summary>
    public void Apply()
    {
        var layout = _layouts.Layout;
        foreach (var (_, _, panel) in _zones)
        {
            panel.Children.Clear();
        }

        foreach (var id in _pins.Keys.Except(layout.All).ToList())
        {
            _ids.Remove(_pins[id]);
            _pins.Remove(id);
        }

        foreach (var (zone, _, panel) in _zones)
        {
            foreach (var id in layout.Zone(zone))
            {
                if (Element(id) is { } element)
                {
                    panel.Children.Add(element);
                }
            }
        }

        BindPins();
    }

    // ----- Drag from the chevron list (the window forwards the mouse of the list's cells) -----

    public void BeginExternal(string pinId)
    {
        _external = true;
        Begin(pinId, null);
    }

    /// <summary><paramref name="point"/>: the pointer relative to the bar.</summary>
    public void TrackExternal(Point point)
    {
        if (point.Y < -8 || point.Y > _root.ActualHeight + 8 || point.X < 0 || point.X > _root.ActualWidth)
        {
            _target = null;
            _caret.Visibility = Visibility.Collapsed;
            return;
        }

        Track(point);
    }

    /// <summary>Pins the icon where it was dropped; false when it was not dropped on the bar.</summary>
    public bool DropExternal()
    {
        var dropped = _target is not null;
        Drop();
        return dropped;
    }

    public void CancelExternal() => End();

    // ----- Drag inside the bar -----

    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!IsDragging && ItemAt(e.OriginalSource as DependencyObject) is { } item)
        {
            _pressed = item;
            _pressPoint = e.GetPosition(_root);
        }
    }

    private void OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_external)
        {
            return;
        }

        var point = e.GetPosition(_root);
        if (IsDragging)
        {
            Track(point);
            return;
        }

        if (_pressed is not null && e.LeftButton == MouseButtonState.Pressed
            && (Math.Abs(point.X - _pressPoint.X) > DragThreshold || Math.Abs(point.Y - _pressPoint.Y) > DragThreshold)
            && _ids.TryGetValue(_pressed, out var id))
        {
            Begin(id, _pressed);
            // Taking the mouse from the button cancels its click: no menu opens on release.
            _root.CaptureMouse();
            Track(point);
        }
    }

    private void OnPreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        _pressed = null;
        if (IsDragging && !_external)
        {
            Drop();
            e.Handled = true;
        }
    }

    private void OnLostMouseCapture(object sender, MouseEventArgs e)
    {
        // Routed: the pressed button losing the mouse to the bar bubbles up here too.
        if (IsDragging && !_external && ReferenceEquals(e.OriginalSource, _root))
        {
            End();
        }
    }

    // ----- Shared -----

    private void Begin(string id, FrameworkElement? element)
    {
        _dragId = id;
        _dragElement = element;
        _target = null;
        _takeOff = false;
        if (element is not null)
        {
            element.Opacity = 0.45;
        }

        foreach (var (zone, frame, _) in _zones)
        {
            frame.SetResourceReference(Border.BackgroundProperty, "Bar.Hover");
            // Room to drop into an empty zone.
            frame.MinWidth = zone == TopBarZone.Center ? 120 : 48;
        }
    }

    private void Track(Point point)
    {
        if (_dragId is null)
        {
            return;
        }

        // Pulled down off the bar: a pinned icon goes back to the chevron list, a built-in item is
        // hidden (shown again from Settings). The WacUI menu always stays.
        _takeOff = !_external
            && (TopBarItems.IsTrayPin(_dragId) || TopBarItems.IsHideable(_dragId))
            && point.Y > _root.ActualHeight + TakeOffDistance;
        if (_takeOff)
        {
            _target = null;
            _caret.Visibility = Visibility.Collapsed;
            if (_dragElement is not null)
            {
                _dragElement.Opacity = 0.15;
            }

            return;
        }

        if (_dragElement is not null)
        {
            _dragElement.Opacity = 0.45;
        }

        var zone = ZoneAt(point.X);
        var (_, frame, panel) = _zones.First(z => z.Zone == zone);
        var order = _layouts.Layout.Zone(zone).Where(i => i != _dragId).ToList();
        var shown = panel.Children.OfType<FrameworkElement>()
            .Where(c => c != _dragElement && c.IsVisible && _ids.ContainsKey(c))
            .ToList();

        double caretX;
        int index;
        var before = shown.FirstOrDefault(c => Left(c) + (c.ActualWidth / 2) > point.X);
        if (before is not null)
        {
            caretX = Left(before);
            index = order.IndexOf(_ids[before]);
        }
        else if (shown.Count > 0)
        {
            var last = shown[^1];
            caretX = Left(last) + last.ActualWidth;
            index = order.IndexOf(_ids[last]) + 1;
        }
        else
        {
            caretX = Left(frame) + (frame.ActualWidth / 2);
            index = order.Count;
        }

        _target = (zone, Math.Max(index, 0));
        Canvas.SetLeft(_caret, caretX - 1);
        Canvas.SetTop(_caret, (_root.ActualHeight - CaretHeight) / 2);
        _caret.Visibility = Visibility.Visible;
    }

    private void Drop()
    {
        var id = _dragId;
        var target = _target;
        var takeOff = _takeOff;
        End();
        if (id is null)
        {
            return;
        }

        if (takeOff)
        {
            _layouts.Update(TopBarLayouts.Hide(_layouts.Layout, id));
        }
        else if (target is { } t)
        {
            _layouts.Update(TopBarLayouts.Move(_layouts.Layout, id, t.Zone, t.Index));
        }
    }

    private void End()
    {
        if (_dragElement is not null)
        {
            _dragElement.Opacity = 1;
        }

        _dragId = null;
        _dragElement = null;
        _external = false;
        _target = null;
        _takeOff = false;
        _pressed = null;
        _caret.Visibility = Visibility.Collapsed;
        foreach (var (_, frame, _) in _zones)
        {
            frame.Background = null;
            frame.MinWidth = 0;
        }

        if (_root.IsMouseCaptured)
        {
            _root.ReleaseMouseCapture();
        }
    }

    /// <summary>The centre zone around the middle of the screen, else the side the pointer is on.</summary>
    private TopBarZone ZoneAt(double x)
    {
        var middle = _root.ActualWidth / 2;
        var center = _zones.First(z => z.Zone == TopBarZone.Center).Frame;
        var reach = Math.Max(center.ActualWidth / 2 + 24, 60);
        if (Math.Abs(x - middle) <= reach)
        {
            return TopBarZone.Center;
        }

        return x < middle ? TopBarZone.Left : TopBarZone.Right;
    }

    private double Left(FrameworkElement element) => element.TranslatePoint(new Point(0, 0), _root).X;

    /// <summary>The item (a direct child of a zone) under <paramref name="source"/>.</summary>
    private FrameworkElement? ItemAt(DependencyObject? source)
    {
        var current = source;
        while (current is not null)
        {
            var parent = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
            if (parent is Panel panel && _zones.Any(z => z.Panel == panel))
            {
                return current as FrameworkElement;
            }

            current = parent;
        }

        return null;
    }

    private FrameworkElement? Element(string id)
    {
        if (_builtIn.TryGetValue(id, out var element))
        {
            return element;
        }

        if (!TopBarItems.IsTrayPin(id))
        {
            return null;
        }

        if (!_pins.TryGetValue(id, out var pin))
        {
            pin = _createPin();
            _pins[id] = pin;
            _ids[pin] = id;
        }

        return pin;
    }

    /// <summary>A pin shows its app's icon while the app runs; hidden otherwise (its place is kept).</summary>
    private void BindPins()
    {
        foreach (var (id, pin) in _pins)
        {
            pin.DataContext = _tray.FindPinned(id);
        }
    }

    private void OnLayoutChanged(object? sender, EventArgs e) => Apply();

    private void OnTrayIconsChanged(object? sender, NotifyCollectionChangedEventArgs e) => BindPins();
}
