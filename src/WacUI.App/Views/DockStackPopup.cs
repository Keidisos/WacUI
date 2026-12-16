using System.Collections.Specialized;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Extensions.Logging;
using Microsoft.VisualBasic.FileIO;
using WacUI.Core.Dock;
using WacUI.Interop;
using WacUI.Services;
using WacUI.Themes;
using WacUI.ViewModels;

namespace WacUI.Views;

/// <summary>
/// The contents of a Dock stack, above its icon, as on macOS: a fan of up to ten items curving
/// up from the Dock, a grid, or a list. A click on an item opens it; a folder opens inside the
/// grid or list (with a way back) and in File Explorer from a fan. Ctrl+click, Shift+click and
/// Ctrl+A select several items; a right-click opens a menu for the selection (WacUI's actions,
/// then "More options": File Explorer's own menu). Items can be dragged out (copied or moved
/// like from File Explorer). Closes on a click elsewhere, Esc, or an opening.
/// </summary>
internal sealed class DockStackPopup
{
    // Sizes, in DIP.
    private const double TileThumb = 56;
    private const double ListThumb = 20;
    private const double FanThumb = 44;
    private const double FanStep = 54;
    private const double FanGap = 4;
    private const double FanRowWidth = 250;
    private const double FanPad = 16;
    private const double ListWidth = 300;
    private const double ContentMaxHeight = 430;
    private const int MaxColumns = 6;

    /// <summary>A click on the stack's icon that closed it must not reopen it at once.</summary>
    private static readonly TimeSpan ReopenGuard = TimeSpan.FromMilliseconds(350);

    private readonly ShellIconProvider _icons;
    private readonly Func<double> _scale;
    private readonly DockViewModel _vm;
    private readonly Func<nint> _owner;
    private readonly ILogger _logger;
    private readonly Popup _cardPopup;
    private readonly Popup _fanPopup;
    private readonly Border _card;
    private readonly Border _fanHost = new();
    private readonly Stack<string> _back = new();

    // Items shown, in their order, and the selection (paths).
    private readonly List<ItemView> _items = [];
    private readonly HashSet<string> _selected = new(StringComparer.OrdinalIgnoreCase);
    private string? _selectionAnchor;
    private Brush? _selectionBrush;

    private IDockStack? _stack;
    private string _folder = string.Empty;
    private Point _anchor;
    private StackView? _viewOverride;
    private CancellationTokenSource? _loading;
    private IDockStack? _closedStack;
    private DateTime _closedAtUtc = DateTime.MinValue;
    private Point _pressPoint;
    private StackEntry? _pressed;
    private bool _dragging;
    private bool _menuOpen;
    private ItemView? _renaming;
    private TextBox? _renameBox;

    /// <param name="target">Element the anchor points are relative to (the Dock's root).</param>
    /// <param name="scale">Screen scale of the Dock, for thumbnail sizes.</param>
    /// <param name="owner">The Dock's window: owner of the dialogs the items' actions open.</param>
    public DockStackPopup(FrameworkElement target, ShellIconProvider icons, Func<double> scale, DockViewModel vm, Func<nint> owner, ILogger logger)
    {
        _icons = icons;
        _scale = scale;
        _vm = vm;
        _owner = owner;
        _logger = logger;

        _card = new Border();
        _card.SetResourceReference(FrameworkElement.StyleProperty, "PopupCard");
        // A click on empty space clears the selection (items handle their own clicks).
        _card.MouseLeftButtonDown += (_, _) => ClearSelection();
        _cardPopup = NewPopup(target, _card);
        Glass.Attach(_cardPopup);
        Motion.Attach(_cardPopup, Motion.Slide); // rises from the Dock

        // A fan has no card: its rows float over the desktop, so no material under it. Its
        // canvas changes with each opening, inside this host (kept for the keyboard handling).
        _fanPopup = NewPopup(target, _fanHost);
    }

    public bool IsOpen => _cardPopup.IsOpen || _fanPopup.IsOpen;

    /// <summary>Showing the Recycle Bin: a click selects, items are restored or deleted for good.</summary>
    private bool InBin => _stack?.IsRecycleBin == true;

    /// <summary>The stack shown, while open.</summary>
    public IDockStack? Stack => IsOpen ? _stack : null;

    public event EventHandler? Opened;

    public event EventHandler? Closed;

    /// <summary>Opens <paramref name="stack"/> above <paramref name="anchor"/> (top centre of its icon), or closes it.</summary>
    /// <param name="view">A presentation to use instead of the stack's own (debug).</param>
    public void Toggle(IDockStack stack, Point anchor, StackView? view = null)
    {
        if (IsOpen && ReferenceEquals(_stack, stack))
        {
            Close();
            return;
        }

        if (ReferenceEquals(_closedStack, stack) && DateTime.UtcNow - _closedAtUtc < ReopenGuard)
        {
            // The click on the icon already closed it (a click outside the popup).
            return;
        }

        Close();
        _stack = stack;
        _anchor = anchor;
        _viewOverride = view;
        _back.Clear();
        _selected.Clear();
        _selectionAnchor = null;
        _folder = stack.Stack.Path;
        Show(stack.Contents);
    }

    public void Close()
    {
        _loading?.Cancel();
        _cardPopup.IsOpen = false;
        _fanPopup.IsOpen = false;
    }

    /// <summary>The stack's folder changed: shows the new contents if it is the one open, at its top level.</summary>
    public void Refresh(IDockStack stack)
    {
        if (IsOpen && ReferenceEquals(_stack, stack) && _back.Count == 0 && _renaming is null)
        {
            Show(stack.Contents);
        }
    }

    // ----- Building -----

    private Popup NewPopup(FrameworkElement target, UIElement child)
    {
        var popup = new Popup
        {
            Child = child,
            AllowsTransparency = true,
            Placement = PlacementMode.Relative,
            PlacementTarget = target,
            StaysOpen = false,
        };
        // Before PopupKeyboard's Esc (the popup is the outermost element of the route).
        popup.PreviewKeyDown += OnKeyDown;
        PopupKeyboard.Attach(popup);
        popup.Opened += (_, _) =>
        {
            if (PresentationSource.FromVisual(popup.Child) is HwndSource source)
            {
                source.RemoveHook(OnPopupMessage);
                source.AddHook(OnPopupMessage);
            }

            Opened?.Invoke(this, EventArgs.Empty);
        };
        popup.Closed += (_, _) =>
        {
            if (_cardPopup.IsOpen || _fanPopup.IsOpen)
            {
                return; // switching between a fan and a card
            }

            _loading?.Cancel();
            _renaming = null;
            _renameBox = null;
            _closedStack = _stack;
            _closedAtUtc = DateTime.UtcNow;
            _logger.LogDebug("Stack closed ({Name})", _stack?.Name);
            Closed?.Invoke(this, EventArgs.Empty);
        };
        return popup;
    }

    private void Show(StackContents contents)
    {
        if (_stack is null)
        {
            return;
        }

        _loading?.Cancel();
        _loading = new CancellationTokenSource();
        _items.Clear();
        _renaming = null;
        _renameBox = null;
        _selectionBrush = SelectionBrush();
        var view = DockStacks.ViewFor(_viewOverride ?? _stack.Stack.View, contents.Entries.Count);
        if (!contents.FolderExists || contents.Entries.Count == 0)
        {
            view = StackView.List; // a card with the message
        }
        else if (_back.Count > 0 && view == StackView.Fan)
        {
            view = StackView.Grid; // inside a folder: a grid, as on macOS
        }

        if (view == StackView.Fan)
        {
            _cardPopup.IsOpen = false;
            ShowFan(contents, _loading.Token);
        }
        else
        {
            _fanPopup.IsOpen = false;
            ShowCard(contents, view, _loading.Token);
        }

        // Items gone (deleted, renamed) leave the selection.
        _selected.IntersectWith(_items.Select(i => i.Entry.Path));
        _logger.LogDebug("Stack {Name} shown as {View}: {Count} of {Total} item(s) in {Folder}",
            _stack.Name, view, contents.Entries.Count, contents.Total, _folder);
    }

    private void ShowCard(StackContents contents, StackView view, CancellationToken cancel)
    {
        var header = new DockPanel { Margin = new Thickness(6, 2, 2, 6), LastChildFill = true };
        if (_back.Count > 0)
        {
            var back = GlyphButton("", "Retour", () => Navigate(_back.Pop()));
            DockPanel.SetDock(back, Dock.Left);
            header.Children.Add(back);
        }

        var explorer = GlyphButton("", InBin ? "Ouvrir la Corbeille" : "Ouvrir dans l'Explorateur", () => OpenAndClose(_folder));
        DockPanel.SetDock(explorer, Dock.Right);
        header.Children.Add(explorer);
        if (InBin && contents.Total > 0)
        {
            var empty = GlyphButton("", "Vider la corbeille…", () =>
            {
                Close();
                _vm.EmptyTrash(_owner());
            });
            DockPanel.SetDock(empty, Dock.Right);
            header.Children.Add(empty);
        }
        var title = new TextBlock
        {
            Text = _back.Count > 0 ? Path.GetFileName(_folder) : _stack!.Name,
            Margin = new Thickness(4, 0, 8, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        title.SetResourceReference(FrameworkElement.StyleProperty, "PanelTitle");
        header.Children.Add(title);

        var body = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        body.Children.Add(header);

        if (contents.Hidden > 0)
        {
            var more = new Button
            {
                Content = $"{contents.Hidden} autre{(contents.Hidden > 1 ? "s" : string.Empty)} élément{(contents.Hidden > 1 ? "s" : string.Empty)} dans l'Explorateur",
                Margin = new Thickness(0, 4, 0, 0),
            };
            more.SetResourceReference(FrameworkElement.StyleProperty, "MenuEntry");
            more.Click += (_, _) => OpenAndClose(_folder);
            DockPanel.SetDock(more, Dock.Bottom);
            body.Children.Add(more);
        }

        FrameworkElement list;
        if (!contents.FolderExists || contents.Entries.Count == 0)
        {
            var message = new TextBlock
            {
                Text = InBin ? "La corbeille est vide." : contents.FolderExists ? "Ce dossier est vide." : "Ce dossier est introuvable.",
                Margin = new Thickness(10, 6, 10, 10),
                Width = ListWidth - 20,
            };
            message.SetResourceReference(FrameworkElement.StyleProperty, "SecondaryText");
            list = message;
        }
        else if (view == StackView.List)
        {
            var rows = new StackPanel { Width = ListWidth };
            foreach (var entry in contents.Entries)
            {
                rows.Children.Add(ListRow(entry, cancel));
            }

            list = Scroll(rows);
        }
        else
        {
            var columns = Math.Clamp((int)Math.Ceiling(Math.Sqrt(contents.Entries.Count)), 3, MaxColumns);
            var tiles = new WrapPanel { Width = columns * 92 };
            foreach (var entry in contents.Entries)
            {
                tiles.Children.Add(Tile(entry, cancel));
            }

            list = Scroll(tiles);
        }

        body.Children.Add(list);
        _card.Child = body;
        PlaceCard();
        if (!_cardPopup.IsOpen)
        {
            _cardPopup.IsOpen = true;
        }
    }

    private static ScrollViewer Scroll(FrameworkElement content) => new()
    {
        Content = content,
        MaxHeight = ContentMaxHeight,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Focusable = false,
    };

    /// <summary>Centred above the anchor, its bottom just above the magnified icons.</summary>
    private void PlaceCard()
    {
        _card.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var margin = _card.Margin;
        var width = _card.DesiredSize.Width - margin.Left - margin.Right;
        var height = _card.DesiredSize.Height - margin.Top - margin.Bottom;
        var slide = _card.RenderTransform as TranslateTransform;
        _cardPopup.HorizontalOffset = _anchor.X - (width / 2) + (slide?.X ?? 0);
        _cardPopup.VerticalOffset = _anchor.Y - height + (slide?.Y ?? 0);
    }

    private Button Tile(StackEntry entry, CancellationToken cancel)
    {
        var image = new Image { Width = TileThumb, Height = TileThumb, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var name = new TextBlock
        {
            Text = entry.Name,
            FontSize = 12,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            LineHeight = 15,
            MaxHeight = 30,
        };
        var nameSlot = new Grid { Margin = new Thickness(0, 6, 0, 0), Children = { name } };
        var tile = new Button { Content = new StackPanel { Children = { image, nameSlot } }, ToolTip = entry.Name };
        tile.SetResourceReference(FrameworkElement.StyleProperty, "StackTile");
        Wire(new ItemView(entry, tile, nameSlot, name, selected => tile.Background = selected ? _selectionBrush : Brushes.Transparent));
        _ = LoadThumbnailAsync(image, entry, TileThumb, cancel);
        return tile;
    }

    private Button ListRow(StackEntry entry, CancellationToken cancel)
    {
        var image = new Image { Width = ListThumb, Height = ListThumb, Margin = new Thickness(0, 0, 8, 0), Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var row = new DockPanel();
        DockPanel.SetDock(image, Dock.Left);
        row.Children.Add(image);
        if (entry.IsFolder)
        {
            var chevron = Glyph("", 10);
            DockPanel.SetDock(chevron, Dock.Right);
            row.Children.Add(chevron);
        }

        var name = new TextBlock { Text = entry.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var nameSlot = new Grid { VerticalAlignment = VerticalAlignment.Center, Children = { name } };
        row.Children.Add(nameSlot);
        var button = new Button { Content = row };
        button.SetResourceReference(FrameworkElement.StyleProperty, "PanelRow");
        Wire(new ItemView(entry, button, nameSlot, name, selected => button.Background = selected ? _selectionBrush : Brushes.Transparent));
        _ = LoadThumbnailAsync(image, entry, ListThumb, cancel);
        return button;
    }

    /// <summary>The selection's colour: the accent, light enough to read the names on it.</summary>
    private Brush SelectionBrush()
    {
        var accent = (_card.TryFindResource("Accent") as SolidColorBrush)?.Color ?? Colors.DodgerBlue;
        var brush = new SolidColorBrush(Color.FromArgb(0x60, accent.R, accent.G, accent.B));
        brush.Freeze();
        return brush;
    }

    // ----- Fan -----

    /// <summary>
    /// Rows rising from the stack's icon and bending to the right (DockStacks.Fan), the newest
    /// item closest to the Dock, and "Open in File Explorer" on top. The rows fly out of the
    /// stack one after the other.
    /// </summary>
    private void ShowFan(StackContents contents, CancellationToken cancel)
    {
        var entries = contents.Entries.Take(DockStacks.FanCapacity).ToList();
        var slots = DockStacks.Fan(entries.Count + 1, FanStep, FanGap);
        var maxX = slots.Max(s => s.X);
        var iconCentre = FanRowWidth - (FanThumb / 2);
        var originX = iconCentre + FanPad;
        var height = -slots[^1].Y + (FanStep / 2) + FanPad;
        var canvas = new Canvas { Width = originX + maxX + (FanThumb / 2) + (FanPad * 3), Height = height, Background = null };

        for (var i = 0; i <= entries.Count; i++)
        {
            var slot = slots[i];
            FrameworkElement row;
            if (i < entries.Count)
            {
                row = FanRow(entries[i], cancel);
            }
            else
            {
                var hidden = contents.Total - entries.Count;
                row = FanAction(hidden > 0 ? $"{hidden} autre{(hidden > 1 ? "s" : string.Empty)} dans l'Explorateur"
                    : InBin ? "Ouvrir la Corbeille" : "Ouvrir dans l'Explorateur");
            }

            Canvas.SetLeft(row, originX + slot.X - iconCentre);
            Canvas.SetTop(row, height + slot.Y - (FanThumb / 2));
            var fly = new TranslateTransform();
            var tilt = new RotateTransform(slot.Angle, iconCentre, FanThumb / 2);
            row.RenderTransform = new TransformGroup { Children = { tilt, fly } };
            canvas.Children.Add(row);
            FlyOut(row, fly, tilt, slot, i);
        }

        _fanHost.Child = canvas;
        _fanPopup.HorizontalOffset = _anchor.X - originX;
        _fanPopup.VerticalOffset = _anchor.Y - height;
        _fanPopup.IsOpen = true;
    }

    private Button FanRow(StackEntry entry, CancellationToken cancel)
    {
        var image = new Image { Width = FanThumb, Height = FanThumb, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var name = new TextBlock { Text = entry.Name };
        var (content, label) = FanContent(name, image, () => _selected.Contains(entry.Path));
        var button = new Button { Content = content, ToolTip = entry.Name };
        button.SetResourceReference(FrameworkElement.StyleProperty, "FanRow");
        Wire(new ItemView(entry, button, (Grid)label.Child, name, selected => PaintLabel(label, selected)));
        _ = LoadThumbnailAsync(image, entry, FanThumb, cancel);
        return button;
    }

    private Button FanAction(string text)
    {
        var circle = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(17),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = Glyph("", 14),
        };
        circle.SetResourceReference(Border.BackgroundProperty, "Label.Background");
        circle.SetResourceReference(Border.BorderBrushProperty, "Popup.Border");
        circle.BorderThickness = new Thickness(1);
        var (content, _) = FanContent(new TextBlock { Text = text }, new Grid { Width = FanThumb, Height = FanThumb, Children = { circle } }, () => false);
        var button = new Button { Content = content };
        button.SetResourceReference(FrameworkElement.StyleProperty, "FanRow");
        AutomationProperties.SetName(button, text);
        button.Click += (_, _) => OpenAndClose(_folder);
        return button;
    }

    /// <summary>A fan row: the name in a label, right-aligned, then the picture.</summary>
    private static (Grid Row, Border Label) FanContent(TextBlock text, FrameworkElement picture, Func<bool> isSelected)
    {
        text.FontSize = 12;
        text.MaxWidth = FanRowWidth - FanThumb - 30;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        var label = new Border
        {
            Padding = new Thickness(8, 2, 8, 3),
            Margin = new Thickness(0, 0, 8, 0),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new Grid { Children = { text } },
        };
        PaintLabel(label, false);
        label.SetResourceReference(Border.BorderBrushProperty, "Popup.Border");
        label.SetResourceReference(TextElement.FontFamilyProperty, "UiFont");
        TextOptions.SetTextFormattingMode(label, TextFormattingMode.Display);

        var grid = new Grid { Width = FanRowWidth, Height = FanThumb, Background = Brushes.Transparent };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(FanThumb) });
        Grid.SetColumn(picture, 1);
        grid.Children.Add(label);
        grid.Children.Add(picture);

        // The label lights up under the pointer, as the hover does elsewhere, and when selected.
        grid.MouseEnter += (_, _) => PaintLabel(label, true);
        grid.MouseLeave += (_, _) => PaintLabel(label, isSelected());
        return (grid, label);
    }

    private static void PaintLabel(Border label, bool lit)
    {
        label.SetResourceReference(Border.BackgroundProperty, lit ? "Accent" : "Label.Background");
        label.SetResourceReference(TextElement.ForegroundProperty, lit ? "Accent.Foreground" : "Popup.Foreground");
    }

    private static void FlyOut(UIElement row, TranslateTransform fly, RotateTransform tilt, FanSlot slot, int index)
    {
        if (!SystemParameters.ClientAreaAnimation)
        {
            return;
        }

        var duration = new Duration(TimeSpan.FromMilliseconds(230));
        var begin = TimeSpan.FromMilliseconds(index * 14);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        DoubleAnimation From(double from, double to) => new(from, to, duration) { BeginTime = begin, EasingFunction = ease, FillBehavior = FillBehavior.Stop };

        // From the stack's icon (the canvas origin) to the row's place.
        fly.BeginAnimation(TranslateTransform.XProperty, From(-slot.X, 0));
        fly.BeginAnimation(TranslateTransform.YProperty, From(-slot.Y, 0));
        tilt.BeginAnimation(RotateTransform.AngleProperty, From(0, slot.Angle));
        row.Opacity = 0;
        row.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(120))) { BeginTime = begin });
    }

    // ----- Items: open, select, drag out -----

    /// <summary>An item shown: its button, where its name is (for renaming) and how it shows selected.</summary>
    private sealed record ItemView(StackEntry Entry, Button Button, Grid NameSlot, TextBlock Name, Action<bool> Mark);

    private void Wire(ItemView view)
    {
        var (entry, button) = (view.Entry, view.Button);
        _items.Add(view);
        view.Mark(_selected.Contains(entry.Path));
        AutomationProperties.SetName(button, entry.Name);
        button.PreviewMouseLeftButtonDown += (_, e) =>
        {
            _pressed = entry;
            _pressPoint = e.GetPosition(null);
        };
        button.PreviewMouseMove += (_, e) =>
        {
            if (_pressed == entry && !_dragging && e.LeftButton == MouseButtonState.Pressed
                && (e.GetPosition(null) - _pressPoint).Length > SystemParameters.MinimumHorizontalDragDistance * 2)
            {
                DragOut(button, entry);
            }
        };
        button.Click += (_, _) =>
        {
            _pressed = null;
            var modifiers = Keyboard.Modifiers;
            if (modifiers.HasFlag(ModifierKeys.Control))
            {
                ToggleSelected(entry);
            }
            else if (modifiers.HasFlag(ModifierKeys.Shift))
            {
                SelectRange(entry);
            }
            else if (InBin)
            {
                SelectOnly(entry); // deleted items do not open
            }
            else
            {
                ClearSelection();
                Activate(entry);
            }
        };
        button.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (!_selected.Contains(entry.Path))
            {
                SelectOnly(entry);
            }

            OpenItemMenu(button);
        };
    }

    /// <summary>Opens an item: a file with its app, a folder in place (grid, list) or in File Explorer (fan).</summary>
    private void Activate(StackEntry entry)
    {
        if (entry.IsFolder && !_fanPopup.IsOpen)
        {
            _back.Push(_folder);
            Navigate(entry.Path);
        }
        else
        {
            OpenAndClose(entry.Path);
        }
    }

    private void Navigate(string folder)
    {
        _folder = folder;
        _selected.Clear();
        _selectionAnchor = null;
        _ = ShowFolderAsync();
    }

    private IReadOnlyList<StackEntry> SelectedEntries() =>
        _items.Where(i => _selected.Contains(i.Entry.Path)).Select(i => i.Entry).ToList();

    private void SelectOnly(StackEntry entry)
    {
        _selected.Clear();
        _selected.Add(entry.Path);
        _selectionAnchor = entry.Path;
        Repaint();
    }

    private void ToggleSelected(StackEntry entry)
    {
        if (!_selected.Remove(entry.Path))
        {
            _selected.Add(entry.Path);
        }

        _selectionAnchor = entry.Path;
        Repaint();
    }

    /// <summary>Shift+click: everything from the last item clicked to this one.</summary>
    private void SelectRange(StackEntry entry)
    {
        var to = _items.FindIndex(i => i.Entry == entry);
        var from = _selectionAnchor is null ? -1 : _items.FindIndex(i => string.Equals(i.Entry.Path, _selectionAnchor, StringComparison.OrdinalIgnoreCase));
        if (from < 0)
        {
            SelectOnly(entry);
            return;
        }

        _selected.Clear();
        for (var i = Math.Min(from, to); i <= Math.Max(from, to); i++)
        {
            _selected.Add(_items[i].Entry.Path);
        }

        Repaint();
    }

    private void SelectAll()
    {
        _selected.UnionWith(_items.Select(i => i.Entry.Path));
        Repaint();
    }

    private void ClearSelection()
    {
        if (_selected.Count > 0)
        {
            _selected.Clear();
            Repaint();
        }
    }

    private void Repaint()
    {
        foreach (var item in _items)
        {
            item.Mark(_selected.Contains(item.Entry.Path));
        }
    }

    /// <summary>
    /// Ctrl+A selects everything, Enter opens the selection, F2 renames it, Delete sends it
    /// to the Recycle Bin. While renaming, Enter keeps the name and Esc cancels.
    /// </summary>
    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (_renaming is not null)
        {
            if (e.Key is Key.Enter or Key.Escape)
            {
                EndRename(commit: e.Key == Key.Enter);
                e.Handled = true;
            }

            return;
        }

        var selection = SelectedEntries();
        switch (e.Key)
        {
            case Key.A when Keyboard.Modifiers == ModifierKeys.Control:
                SelectAll();
                break;
            case Key.Delete when InBin && selection.Count > 0:
                BinVerb(selection, "delete", "Delete for good");
                break;
            case Key.Enter or Key.F2 when InBin:
                return;
            case Key.Enter when selection.Count > 0:
                OpenAll(selection);
                break;
            case Key.F2 when selection.Count == 1:
                BeginRename(selection[0]);
                break;
            case Key.Delete when selection.Count > 0:
                Recycle(selection);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    /// <summary>
    /// Drags an item out of the stack as files (the whole selection if the item is part of
    /// it): dropped in a folder they are copied or moved, as from File Explorer. The stack
    /// stays open during the drag and closes after it.
    /// </summary>
    private void DragOut(UIElement source, StackEntry entry)
    {
        _pressed = null;
        _dragging = true;
        IReadOnlyList<StackEntry> entries = _selected.Contains(entry.Path) ? SelectedEntries() : [entry];
        SetStaysOpen(true);
        try
        {
            DataObject data;
            var effects = DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link;
            if (InBin)
            {
                // The bin's own data: dropped in a folder, the items are restored there.
                if (ShellContextMenu.CreateDataObject(SelectionOf(entries)) is not { } shellData)
                {
                    _logger.LogWarning("No drag data for the Recycle Bin items: {Failure}", ShellContextMenu.LastFailure);
                    return;
                }

                data = new DataObject(shellData);
                effects = DragDropEffects.Move | DragDropEffects.Copy;
            }
            else
            {
                data = new DataObject(DataFormats.FileDrop, entries.Select(e => e.Path).ToArray());
            }

            var effect = DragDrop.DoDragDrop(source, data, effects);
            _logger.LogInformation("{Count} stack item(s) dragged out ({Effect})", entries.Count, effect);
        }
        finally
        {
            _dragging = false;
            SetStaysOpen(false);
            Close();
        }
    }

    /// <summary>Lets the popups stay open while something else has the mouse (a drag, a menu).</summary>
    private void SetStaysOpen(bool stay)
    {
        // Back to false, an open popup takes the mouse again (a click elsewhere closes it).
        _cardPopup.StaysOpen = stay;
        _fanPopup.StaysOpen = stay;
    }

    private async Task ShowFolderAsync()
    {
        if (_stack is null)
        {
            return;
        }

        var folder = _folder;
        var sort = _stack.Stack.Sort;
        var contents = await Task.Run(() => DockStacks.Read(folder, sort));
        if (IsOpen && folder == _folder)
        {
            Show(contents);
        }
    }

    /// <summary>The folder shown was changed by an action: read again (the top level follows its watcher).</summary>
    private void ReloadSubfolder()
    {
        if (_back.Count > 0)
        {
            _ = ShowFolderAsync();
        }
    }

    private void OpenAndClose(string path)
    {
        Close();
        _vm.OpenStackEntry(path);
    }

    private async Task LoadThumbnailAsync(Image image, StackEntry entry, double dip, CancellationToken cancel)
    {
        var pixels = (int)Math.Ceiling(dip * _scale());
        var thumbnail = await _icons.GetThumbnailAsync(entry.Path, Math.Max(16, pixels), cancel);
        if (!cancel.IsCancellationRequested)
        {
            image.Source = thumbnail;
        }
    }

    // ----- The items' menu -----

    /// <summary>
    /// WacUI's menu for the selection: open, open with, show in File Explorer, copy, cut,
    /// rename, delete, properties, then "More options" for File Explorer's own menu.
    /// </summary>
    private void OpenItemMenu(FrameworkElement target)
    {
        var selection = SelectedEntries();
        if (selection.Count == 0)
        {
            return;
        }

        var paths = selection.Select(e => e.Path).ToList();
        var single = selection.Count == 1 ? selection[0] : null;
        var menu = ShellMenus.Create(single?.Name ?? $"{selection.Count} éléments");
        if (InBin)
        {
            BinMenu(menu, selection);
        }
        else
        {
            FilesMenu(menu, selection, paths, single);
        }

        menu.Items.Add(new Separator());
        menu.Items.Add(ShellMenus.Entry("Propriétés", () =>
        {
            Close();
            Safely("Properties", () => ShellContextMenu.InvokeVerb(_owner(), SelectionOf(selection), "properties"));
        }));
        menu.Items.Add(ShellMenus.Entry("Plus d'options", () =>
            // Once this menu has closed.
            target.Dispatcher.BeginInvoke(() => ShowShellMenu(selection), System.Windows.Threading.DispatcherPriority.Background)));

        var acted = false;
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            item.Click += (_, _) => acted = true;
        }

        menu.PlacementTarget = target;
        menu.Placement = PlacementMode.MousePoint;
        // Once the menu has let the mouse go.
        menu.Closed += (_, _) => target.Dispatcher.BeginInvoke(() => AfterMenu(acted));
        _menuOpen = true;
        SetStaysOpen(true);
        menu.IsOpen = true;
        _logger.LogDebug("Stack item menu opened for {Count} item(s)", selection.Count);
    }

    /// <summary>Recycle Bin items: put back where they were deleted from, or deleted for good.</summary>
    private void BinMenu(ContextMenu menu, IReadOnlyList<StackEntry> selection)
    {
        menu.Items.Add(ShellMenus.Entry("Restaurer", () => BinVerb(selection, "undelete", "Restore")));
        menu.Items.Add(ShellMenus.Entry("Supprimer définitivement…", () => BinVerb(selection, "delete", "Delete for good")));
    }

    /// <summary>
    /// Runs one of the Recycle Bin's own commands on items: Windows asks for confirmation
    /// and reports conflicts. The bin's watcher then shows its new contents.
    /// </summary>
    private void BinVerb(IReadOnlyList<StackEntry> entries, string verb, string action)
    {
        if (verb != "undelete")
        {
            Close(); // its confirmation takes the foreground
        }

        _logger.LogInformation("{Action}: {Count} Recycle Bin item(s)", action, entries.Count);
        Safely(action, () => ShellContextMenu.InvokeVerb(_owner(), SelectionOf(entries), verb));
    }

    /// <summary>The items for the shell: their paths, or their ID lists for Recycle Bin items.</summary>
    private static ShellSelection SelectionOf(IReadOnlyList<StackEntry> entries) =>
        entries.All(e => e.ShellId is not null)
            ? ShellSelection.FromIds(entries.Select(e => e.ShellId!).ToList())
            : ShellSelection.FromPaths(entries.Select(e => e.Path).ToList());

    private void FilesMenu(ContextMenu menu, IReadOnlyList<StackEntry> selection, IReadOnlyList<string> paths, StackEntry? single)
    {
        menu.Items.Add(ShellMenus.Entry(single is null ? $"Ouvrir les {selection.Count} éléments" : "Ouvrir", () => OpenAll(selection)));
        if (single is { IsFolder: false })
        {
            menu.Items.Add(ShellMenus.Entry("Ouvrir avec…", () =>
            {
                Close();
                Safely("Open with", () => ShellContextMenu.OpenWith(_owner(), single.Path));
            }));
        }

        menu.Items.Add(ShellMenus.Entry("Afficher dans l'Explorateur", () =>
        {
            Close();
            Safely("Show in File Explorer", () => ShellItems.SelectInExplorer(_folder, paths));
        }));
        menu.Items.Add(new Separator());
        menu.Items.Add(ShellMenus.Entry("Copier", () => ToClipboard(paths, cut: false)));
        menu.Items.Add(ShellMenus.Entry("Couper", () => ToClipboard(paths, cut: true)));
        if (single is not null)
        {
            menu.Items.Add(ShellMenus.Entry("Renommer", () => BeginRename(single)));
        }

        menu.Items.Add(ShellMenus.Entry("Supprimer", () => Recycle(selection)));
    }

    /// <summary>
    /// A menu closed. Closed by a click elsewhere, the stack closes too, as on macOS; else it
    /// takes the mouse back, so that the next click elsewhere still closes it.
    /// </summary>
    private void AfterMenu(bool acted)
    {
        _menuOpen = false;
        if (!IsOpen)
        {
            return;
        }

        var host = _fanPopup.IsOpen ? (UIElement)_fanHost : _card;
        if (!acted && (!host.IsMouseOver || !IsPopupWindow(WindowInfo.GetForegroundWindow())))
        {
            Close();
            return;
        }

        SetStaysOpen(true);
        SetStaysOpen(false);
    }

    private bool IsPopupWindow(nint hwnd) =>
        hwnd != 0 && (Handle(_card) == hwnd || Handle(_fanHost) == hwnd);

    private static nint Handle(Visual visual) => PresentationSource.FromVisual(visual) is HwndSource source ? source.Handle : 0;

    /// <summary>
    /// The popup's window lost the activation: another app or the desktop was clicked. The
    /// stack closes, unless a menu, a drag or the other popup (fan, card) took it.
    /// </summary>
    private nint OnPopupMessage(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        const int WM_ACTIVATE = 0x0006;
        if (msg == WM_ACTIVATE && (wParam & 0xFFFF) == 0)
        {
            _card.Dispatcher.BeginInvoke(() =>
            {
                if (IsOpen && !_menuOpen && !_dragging && !IsPopupWindow(WindowInfo.GetForegroundWindow()))
                {
                    _logger.LogDebug("Stack window deactivated: closing");
                    Close();
                }
            });
        }

        return 0;
    }

    /// <summary>File Explorer's own menu for the items ("More options"), at the pointer.</summary>
    private void ShowShellMenu(IReadOnlyList<StackEntry> entries)
    {
        var host = _fanPopup.IsOpen ? (Visual)_fanHost : _card;
        if (!IsOpen || PresentationSource.FromVisual(host) is not HwndSource source)
        {
            return;
        }

        // The shell's submenus ("Send to", "Open with") fill through the owner's messages.
        HwndSourceHook hook = (nint hwnd, int msg, nint wParam, nint lParam, ref bool handled) =>
        {
            if (ShellContextMenu.TryHandleMessage((uint)msg, wParam, lParam, out var result))
            {
                handled = true;
                return result;
            }

            return 0;
        };

        var (x, y) = WindowInfo.GetCursorPosition();
        source.AddHook(hook);
        _menuOpen = true;
        SetStaysOpen(true);
        var outcome = ShellMenuOutcome.Unavailable;
        try
        {
            outcome = ShellContextMenu.Show(source.Handle, _owner(), SelectionOf(entries), x, y, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogWarning(ex, "File Explorer menu failed");
        }
        finally
        {
            source.RemoveHook(hook);
        }

        _logger.LogInformation("File Explorer menu for {Count} stack item(s): {Outcome} {Failure}", entries.Count, outcome, ShellContextMenu.LastFailure);
        if (outcome == ShellMenuOutcome.Chosen)
        {
            _menuOpen = false;
            Close();
        }
        else
        {
            AfterMenu(acted: false);
        }
    }

    /// <summary>A shell action that must never take WacUI down (shell extensions run in our process).</summary>
    private void Safely(string action, Func<bool> run)
    {
        try
        {
            if (!run())
            {
                _logger.LogWarning("{Action} failed for the stack items", action);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogWarning(ex, "{Action} failed for the stack items", action);
        }
    }

    private void OpenAll(IReadOnlyList<StackEntry> entries)
    {
        if (entries.Count == 1)
        {
            Activate(entries[0]);
            return;
        }

        Close();
        foreach (var entry in entries)
        {
            _vm.OpenStackEntry(entry.Path);
        }
    }

    /// <summary>Copies or cuts files as File Explorer does: pasting in a folder copies or moves them.</summary>
    private void ToClipboard(IReadOnlyList<string> paths, bool cut)
    {
        var files = new StringCollection();
        files.AddRange(paths.ToArray());
        var data = new DataObject();
        data.SetFileDropList(files);
        // DROPEFFECT_MOVE for a cut, DROPEFFECT_COPY | DROPEFFECT_LINK for a copy (as Explorer).
        data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(cut ? 2 : 5)));
        try
        {
            Clipboard.SetDataObject(data, copy: true);
            _logger.LogInformation("{Action} {Count} stack item(s)", cut ? "Cut" : "Copied", paths.Count);
        }
        catch (ExternalException ex)
        {
            _logger.LogWarning(ex, "Clipboard busy: stack items not copied");
            SystemSounds.Beep.Play();
        }
    }

    private void Recycle(IReadOnlyList<StackEntry> entries)
    {
        _vm.Recycle(entries.Select(e => e.Path));
        ReloadSubfolder();
    }

    // ----- Renaming, in place -----

    private void BeginRename(StackEntry entry)
    {
        EndRename(commit: false);
        var view = _items.FirstOrDefault(i => i.Entry == entry);
        if (view is null)
        {
            return;
        }

        var box = new TextBox
        {
            Text = entry.Name,
            FontSize = view.Name.FontSize,
            MinWidth = 60,
            Padding = new Thickness(2, 0, 2, 0),
            BorderThickness = new Thickness(1),
            TextAlignment = view.Name.TextAlignment,
            TextWrapping = view.Name.TextWrapping,
            MaxWidth = view.Name.MaxWidth,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        box.SetResourceReference(Control.BackgroundProperty, "Label.Background");
        box.SetResourceReference(Control.ForegroundProperty, "Popup.Foreground");
        box.SetResourceReference(Control.BorderBrushProperty, "Accent");
        box.SetResourceReference(TextBoxBase.CaretBrushProperty, "Popup.Foreground");
        box.LostKeyboardFocus += (_, _) => EndRename(commit: true);
        view.Name.Visibility = Visibility.Hidden;
        view.NameSlot.Children.Add(box);
        _renaming = view;
        _renameBox = box;
        box.Dispatcher.BeginInvoke(() =>
        {
            box.Focus();
            // The name without its extension, as File Explorer selects it.
            var dot = entry.IsFolder ? -1 : entry.Name.LastIndexOf('.');
            box.Select(0, dot > 0 ? dot : entry.Name.Length);
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private void EndRename(bool commit)
    {
        if (_renaming is not { } view || _renameBox is not { } box)
        {
            return;
        }

        _renaming = null;
        _renameBox = null;
        view.NameSlot.Children.Remove(box);
        view.Name.Visibility = Visibility.Visible;
        var name = box.Text.Trim();
        var entry = view.Entry;
        if (!commit || name.Length == 0 || name == entry.Name)
        {
            return;
        }

        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            SystemSounds.Beep.Play();
            return;
        }

        try
        {
            if (entry.IsFolder)
            {
                FileSystem.RenameDirectory(entry.Path, name);
            }
            else
            {
                FileSystem.RenameFile(entry.Path, name);
            }

            var renamed = Path.Combine(Path.GetDirectoryName(entry.Path) ?? _folder, name);
            _selected.Clear();
            _selected.Add(renamed);
            _selectionAnchor = renamed;
            view.Name.Text = name;
            _logger.LogInformation("Renamed {Path} to {Name}", entry.Path, name);
            ReloadSubfolder();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        {
            _logger.LogWarning(ex, "Could not rename {Path} to {Name}", entry.Path, name);
            SystemSounds.Beep.Play();
        }
    }

#if DEBUG
    /// <summary>Debug: selects the first items and opens their menu (no mouse needed).</summary>
    public void DebugMenuForFirst(int count)
    {
        if (_items.Count == 0)
        {
            return;
        }

        _selected.Clear();
        _selected.UnionWith(_items.Take(count).Select(i => i.Entry.Path));
        Repaint();
        OpenItemMenu(_items[0].Button);
    }

#endif
    // ----- Small parts -----

    private static Button GlyphButton(string glyph, string tip, Action action)
    {
        var button = new Button { Content = Glyph(glyph, 13), ToolTip = tip };
        button.SetResourceReference(FrameworkElement.StyleProperty, "IconButton");
        AutomationProperties.SetName(button, tip);
        button.Click += (_, _) => action();
        return button;
    }

    private static TextBlock Glyph(string glyph, double size)
    {
        var text = new TextBlock
        {
            Text = glyph,
            FontSize = size,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        text.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        return text;
    }
}
