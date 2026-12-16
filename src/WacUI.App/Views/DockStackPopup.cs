using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Extensions.Logging;
using WacUI.Core.Dock;
using WacUI.Services;
using WacUI.Themes;
using WacUI.ViewModels;

namespace WacUI.Views;

/// <summary>
/// The contents of a Dock stack, above its icon, as on macOS: a fan of up to ten items curving
/// up from the Dock, a grid, or a list. A click on an item opens it; a folder opens inside the
/// grid or list (with a way back) and in File Explorer from a fan. Items can be dragged out
/// (copied or moved like from File Explorer). Closes on a click elsewhere, Esc, or an opening.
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
    private readonly Action<string> _open;
    private readonly ILogger _logger;
    private readonly Popup _cardPopup;
    private readonly Popup _fanPopup;
    private readonly Border _card;
    private readonly Stack<string> _back = new();

    private DockStackItemViewModel? _stack;
    private string _folder = string.Empty;
    private Point _anchor;
    private StackView? _viewOverride;
    private CancellationTokenSource? _loading;
    private DockStackItemViewModel? _closedStack;
    private DateTime _closedAtUtc = DateTime.MinValue;
    private Point _pressPoint;
    private StackEntry? _pressed;
    private bool _dragging;

    /// <param name="target">Element the anchor points are relative to (the Dock's root).</param>
    /// <param name="scale">Screen scale of the Dock, for thumbnail sizes.</param>
    /// <param name="open">Opens a file, or a folder in File Explorer.</param>
    public DockStackPopup(FrameworkElement target, ShellIconProvider icons, Func<double> scale, Action<string> open, ILogger logger)
    {
        _icons = icons;
        _scale = scale;
        _open = open;
        _logger = logger;

        _card = new Border();
        _card.SetResourceReference(FrameworkElement.StyleProperty, "PopupCard");
        _cardPopup = NewPopup(target, _card);
        Glass.Attach(_cardPopup);
        Motion.Attach(_cardPopup, Motion.Slide); // rises from the Dock

        // A fan has no card: its rows float over the desktop, so no material under it.
        _fanPopup = NewPopup(target, new Canvas());
    }

    public bool IsOpen => _cardPopup.IsOpen || _fanPopup.IsOpen;

    /// <summary>The stack shown, while open.</summary>
    public DockStackItemViewModel? Stack => IsOpen ? _stack : null;

    public event EventHandler? Opened;

    public event EventHandler? Closed;

    /// <summary>Opens <paramref name="stack"/> above <paramref name="anchor"/> (top centre of its icon), or closes it.</summary>
    /// <param name="view">A presentation to use instead of the stack's own (debug).</param>
    public void Toggle(DockStackItemViewModel stack, Point anchor, StackView? view = null)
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
    public void Refresh(DockStackItemViewModel stack)
    {
        if (IsOpen && ReferenceEquals(_stack, stack) && _back.Count == 0)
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
        PopupKeyboard.Attach(popup);
        popup.Opened += (_, _) => Opened?.Invoke(this, EventArgs.Empty);
        popup.Closed += (_, _) =>
        {
            if (_cardPopup.IsOpen || _fanPopup.IsOpen)
            {
                return; // switching between a fan and a card
            }

            _loading?.Cancel();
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

        _logger.LogDebug("Stack {Name} shown as {View}: {Count} of {Total} item(s) in {Folder}",
            _stack.Name, view, contents.Entries.Count, contents.Total, _folder);
    }

    private void ShowCard(StackContents contents, StackView view, CancellationToken cancel)
    {
        var header = new DockPanel { Margin = new Thickness(6, 2, 2, 6), LastChildFill = true };
        if (_back.Count > 0)
        {
            var back = GlyphButton("", "Retour", () =>
            {
                _folder = _back.Pop();
                _ = ShowFolderAsync();
            });
            DockPanel.SetDock(back, Dock.Left);
            header.Children.Add(back);
        }

        var explorer = GlyphButton("", "Ouvrir dans l'Explorateur", () => OpenAndClose(_folder));
        DockPanel.SetDock(explorer, Dock.Right);
        header.Children.Add(explorer);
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
                Text = contents.FolderExists ? "Ce dossier est vide." : "Ce dossier est introuvable.",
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
            Margin = new Thickness(0, 6, 0, 0),
            FontSize = 12,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            LineHeight = 15,
            MaxHeight = 30,
        };
        var tile = new Button { Content = new StackPanel { Children = { image, name } }, ToolTip = entry.Name };
        tile.SetResourceReference(FrameworkElement.StyleProperty, "StackTile");
        Wire(tile, entry);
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

        row.Children.Add(new TextBlock { Text = entry.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        var button = new Button { Content = row };
        button.SetResourceReference(FrameworkElement.StyleProperty, "PanelRow");
        Wire(button, entry);
        _ = LoadThumbnailAsync(image, entry, ListThumb, cancel);
        return button;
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
                row = FanAction(hidden > 0 ? $"{hidden} autre{(hidden > 1 ? "s" : string.Empty)} dans l'Explorateur" : "Ouvrir dans l'Explorateur");
            }

            Canvas.SetLeft(row, originX + slot.X - iconCentre);
            Canvas.SetTop(row, height + slot.Y - (FanThumb / 2));
            var fly = new TranslateTransform();
            var tilt = new RotateTransform(slot.Angle, iconCentre, FanThumb / 2);
            row.RenderTransform = new TransformGroup { Children = { tilt, fly } };
            canvas.Children.Add(row);
            FlyOut(row, fly, tilt, slot, i);
        }

        _fanPopup.Child = canvas;
        _fanPopup.HorizontalOffset = _anchor.X - originX;
        _fanPopup.VerticalOffset = _anchor.Y - height;
        _fanPopup.IsOpen = true;
    }

    private Button FanRow(StackEntry entry, CancellationToken cancel)
    {
        var image = new Image { Width = FanThumb, Height = FanThumb, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var button = new Button { Content = FanContent(entry.Name, image), ToolTip = entry.Name };
        button.SetResourceReference(FrameworkElement.StyleProperty, "FanRow");
        Wire(button, entry);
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
        var button = new Button { Content = FanContent(text, new Grid { Width = FanThumb, Height = FanThumb, Children = { circle } }) };
        button.SetResourceReference(FrameworkElement.StyleProperty, "FanRow");
        button.Click += (_, _) => OpenAndClose(_folder);
        return button;
    }

    /// <summary>A fan row: the name in a label, right-aligned, then the picture.</summary>
    private static Grid FanContent(string text, FrameworkElement picture)
    {
        var label = new Border
        {
            Padding = new Thickness(8, 2, 8, 3),
            Margin = new Thickness(0, 0, 8, 0),
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = text,
                FontSize = 12,
                MaxWidth = FanRowWidth - FanThumb - 30,
                TextTrimming = TextTrimming.CharacterEllipsis,
            },
        };
        label.SetResourceReference(Border.BackgroundProperty, "Label.Background");
        label.SetResourceReference(Border.BorderBrushProperty, "Popup.Border");
        label.SetResourceReference(TextElement.FontFamilyProperty, "UiFont");
        label.SetResourceReference(TextElement.ForegroundProperty, "Popup.Foreground");
        TextOptions.SetTextFormattingMode(label, TextFormattingMode.Display);

        var grid = new Grid { Width = FanRowWidth, Height = FanThumb, Background = Brushes.Transparent };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(FanThumb) });
        Grid.SetColumn(picture, 1);
        grid.Children.Add(label);
        grid.Children.Add(picture);

        // The label lights up under the pointer, as the hover does elsewhere.
        grid.MouseEnter += (_, _) => label.SetResourceReference(Border.BackgroundProperty, "Accent");
        grid.MouseLeave += (_, _) => label.SetResourceReference(Border.BackgroundProperty, "Label.Background");
        return grid;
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

    // ----- Items: open, enter, drag out -----

    private void Wire(Button button, StackEntry entry)
    {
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
            if (entry.IsFolder && !_fanPopup.IsOpen)
            {
                _back.Push(_folder);
                _folder = entry.Path;
                _ = ShowFolderAsync();
            }
            else
            {
                OpenAndClose(entry.Path);
            }
        };
    }

    /// <summary>
    /// Drags an item out of the stack as files: dropped in a folder it is copied or moved,
    /// as from File Explorer. The stack stays open during the drag and closes after it.
    /// </summary>
    private void DragOut(UIElement source, StackEntry entry)
    {
        _pressed = null;
        _dragging = true;
        _cardPopup.StaysOpen = true;
        _fanPopup.StaysOpen = true;
        try
        {
            var data = new DataObject(DataFormats.FileDrop, new[] { entry.Path });
            var effect = DragDrop.DoDragDrop(source, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
            _logger.LogInformation("Stack item {Name} dragged out ({Effect})", entry.Name, effect);
        }
        finally
        {
            _dragging = false;
            _cardPopup.StaysOpen = false;
            _fanPopup.StaysOpen = false;
            Close();
        }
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

    private void OpenAndClose(string path)
    {
        Close();
        _open(path);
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
