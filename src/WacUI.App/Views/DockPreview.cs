using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using WacUI.Core.Dock;
using WacUI.Interop;
using WacUI.Themes;
using WacUI.ViewModels;

namespace WacUI.Views;

/// <summary>
/// Live previews of a running app's windows, above its Dock icon: shown once the pointer rests
/// on the icon, switched at once to another running app while open, and closed shortly after
/// the pointer leaves both the icon and the previews. Each card shows the window's title, a
/// close button and a DWM thumbnail (the documented API behind the taskbar previews); clicking
/// it brings the window forward.
/// </summary>
internal sealed class DockPreview
{
    private static readonly TimeSpan ShowDelay = TimeSpan.FromMilliseconds(450);
    private static readonly TimeSpan HideDelay = TimeSpan.FromMilliseconds(350);

    // Thumbnail size, in DIP.
    private const double ThumbWidth = 200;
    private const double ThumbHeight = 124;
    private const double MinThumbWidth = 96;
    private const double CardSpacing = 4;

    private readonly Func<bool> _enabled;
    private readonly Func<double> _maxWidth;
    private readonly ILogger _logger;
    private readonly Popup _popup;
    private readonly Border _card;
    private readonly StackPanel _row;
    private readonly DispatcherTimer _showTimer;
    private readonly DispatcherTimer _hideTimer;
    private readonly List<Thumb> _thumbs = [];

    private DockAppItemViewModel? _app;
    private DockAppItemViewModel? _pending;
    private DockAppItemViewModel? _suppressed;
    private Point _anchor;
    private Point _pendingAnchor;
    private Size _placedSize;
    private bool _rendering;
    private long _followUntil;

    /// <param name="target">Element the anchor points are relative to (the Dock's root).</param>
    /// <param name="enabled">Whether previews are on (read on each hover: the setting is live).</param>
    /// <param name="maxWidth">Widest the row of previews may get, in DIP.</param>
    public DockPreview(FrameworkElement target, Func<bool> enabled, Func<double> maxWidth, ILogger logger)
    {
        _enabled = enabled;
        _maxWidth = maxWidth;
        _logger = logger;

        _row = new StackPanel { Orientation = Orientation.Horizontal };
        _card = new Border { Child = _row };
        _card.SetResourceReference(FrameworkElement.StyleProperty, "PopupCard");
        _card.MouseEnter += (_, _) => StopHide();
        _card.MouseLeave += (_, _) => StartHide();
        _card.SizeChanged += (_, _) =>
        {
            // Windows came or went: after this layout pass (the popup still has its old size now).
            if (Math.Abs(_card.ActualWidth - _placedSize.Width) > 0.5 || Math.Abs(_card.ActualHeight - _placedSize.Height) > 0.5)
            {
                _card.Dispatcher.BeginInvoke(Reposition, DispatcherPriority.Render);
            }

            Follow(TimeSpan.FromMilliseconds(150));
        };
        _card.LayoutUpdated += (_, _) => UpdateThumbnails();

        _popup = new Popup
        {
            Child = _card,
            AllowsTransparency = true,
            Placement = PlacementMode.Relative,
            PlacementTarget = target,
            StaysOpen = true,
            Focusable = false,
        };
        Glass.Attach(_popup);
        Motion.Attach(_popup, Motion.Slide); // rises from the Dock
        _popup.Opened += OnOpened;
        _popup.Closed += OnClosed;

        _showTimer = new DispatcherTimer { Interval = ShowDelay };
        _showTimer.Tick += (_, _) =>
        {
            _showTimer.Stop();
            if (_pending is { } app)
            {
                Show(app, _pendingAnchor);
            }
        };
        _hideTimer = new DispatcherTimer { Interval = HideDelay };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            if (!_card.IsMouseOver)
            {
                Close();
            }
        };
    }

    public bool IsOpen => _popup.IsOpen;

    public event EventHandler? Opened;

    public event EventHandler? Closed;

    /// <summary>
    /// The pointer is over <paramref name="item"/> (null: over no item), whose previews would sit
    /// centred above <paramref name="anchor"/> (relative to the target).
    /// </summary>
    public void Hover(DockItemViewModel? item, Point anchor)
    {
        var app = item as DockAppItemViewModel;
        if (!ReferenceEquals(app, _suppressed))
        {
            _suppressed = null;
        }

        if (app is not { IsRunning: true, Running.Windows.Count: > 0 } || ReferenceEquals(app, _suppressed) || !_enabled())
        {
            _showTimer.Stop();
            _pending = null;
            StartHide();
            return;
        }

        if (IsOpen)
        {
            _hideTimer.Stop();
            if (!ReferenceEquals(app, _app))
            {
                Show(app, anchor);
            }

            return;
        }

        if (!ReferenceEquals(app, _pending))
        {
            _pending = app;
            _showTimer.Stop();
            _showTimer.Start();
        }

        _pendingAnchor = anchor;
    }

    /// <summary>The pointer left the Dock.</summary>
    public void Leave()
    {
        _suppressed = null;
        _showTimer.Stop();
        _pending = null;
        StartHide();
    }

    /// <summary>
    /// Closes the previews now (click, drag, menu). With <paramref name="suppress"/>, they stay
    /// away from the icon under the pointer until it moves to another one.
    /// </summary>
    public void Close(bool suppress = false)
    {
        _showTimer.Stop();
        _hideTimer.Stop();
        if (suppress)
        {
            _suppressed = _pending ?? _app;
        }

        _pending = null;
        _popup.IsOpen = false;
    }

    private void StopHide() => _hideTimer.Stop();

    private void StartHide()
    {
        if (IsOpen && !_hideTimer.IsEnabled)
        {
            _hideTimer.Start();
        }
    }

    private void Show(DockAppItemViewModel app, Point anchor)
    {
        _pending = null;
        _hideTimer.Stop();
        if (!ReferenceEquals(app, _app))
        {
            Watch(null);
            Watch(app);
        }

        _anchor = anchor;
        Build();
        if (_popup.IsOpen)
        {
            AttachThumbnails();
            Reposition();
        }
        else
        {
            Reposition();
            _popup.IsOpen = true;
        }
    }

    private void Watch(DockAppItemViewModel? app)
    {
        if (_app is not null)
        {
            _app.PropertyChanged -= OnAppChanged;
        }

        _app = app;
        if (app is not null)
        {
            app.PropertyChanged += OnAppChanged;
        }
    }

    // Windows opened or closed while the previews are shown.
    private void OnAppChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(DockAppItemViewModel.Running) || _app is not { } app || !IsOpen)
        {
            return;
        }

        var windows = app.Running?.Windows ?? [];
        if (windows.Count == 0)
        {
            Close();
            return;
        }

        if (windows.Select(w => w.Handle).SequenceEqual(_thumbs.Select(t => t.Window.Handle)))
        {
            for (var i = 0; i < windows.Count; i++)
            {
                _thumbs[i].SetWindow(windows[i]);
            }

            return;
        }

        _logger.LogDebug("Preview: windows of {Name} changed ({Before} -> {After})", app.Name, _thumbs.Count, windows.Count);
        Build();
        AttachThumbnails();
    }

    // ----- Content -----

    private void Build()
    {
        DetachThumbnails();
        _row.Children.Clear();
        _thumbs.Clear();
        if (_app?.Running is not { } running)
        {
            return;
        }

        var count = running.Windows.Count;
        var width = Math.Clamp(((_maxWidth() - 40) / count) - (2 * Thumb.Padding) - CardSpacing, MinThumbWidth, ThumbWidth);
        var height = width * ThumbHeight / ThumbWidth;
        var owner = (PresentationSource.FromVisual(_popup.PlacementTarget) as HwndSource)?.Handle ?? 0;
        foreach (var window in running.Windows)
        {
            var thumb = new Thumb(window, _app.Icon, width, height, _app.Name);
            thumb.Activate += OnActivate;
            thumb.CloseRequested += OnCloseWindow;
            if (_thumbs.Count > 0)
            {
                thumb.Root.Margin = new Thickness(CardSpacing, 0, 0, 0);
            }

            if (owner != 0)
            {
                thumb.Measure(owner);
            }

            _thumbs.Add(thumb);
            _row.Children.Add(thumb.Root);
        }
    }

    private void OnActivate(object? sender, EventArgs e)
    {
        if (sender is Thumb thumb)
        {
            _logger.LogInformation("Preview: activating {Title}", thumb.Window.Title);
            TopLevelWindows.Activate(thumb.Window.Handle);
            Close(suppress: true);
        }
    }

    private void OnCloseWindow(object? sender, EventArgs e)
    {
        if (sender is Thumb thumb)
        {
            _logger.LogInformation("Preview: close requested for {Title}", thumb.Window.Title);
            TopLevelWindows.Close(thumb.Window.Handle);
        }
    }

    /// <summary>
    /// Centres the card's box above the anchor, its bottom on it (the popup keeps itself on
    /// screen). The popup aligns the card's own box on target + offsets: its margin left out,
    /// its render transform (the opening slide, if under way) counted in.
    /// </summary>
    private void Reposition()
    {
        _card.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var margin = _card.Margin;
        var size = new Size(
            Math.Max(0, _card.DesiredSize.Width - margin.Left - margin.Right),
            Math.Max(0, _card.DesiredSize.Height - margin.Top - margin.Bottom));
        var slide = _card.RenderTransform as TranslateTransform;
        _placedSize = size;
        _popup.HorizontalOffset = _anchor.X - (size.Width / 2) + (slide?.X ?? 0);
        _popup.VerticalOffset = _anchor.Y - size.Height + (slide?.Y ?? 0);
    }

    // ----- Thumbnails -----

    private HwndSource? Source => PresentationSource.FromVisual(_card) as HwndSource;

    private void OnOpened(object? sender, EventArgs e)
    {
        AttachThumbnails();
        Follow(Motion.PopupDuration.TimeSpan + TimeSpan.FromMilliseconds(80)); // the card slides in
        _logger.LogDebug("Preview opened for {Name} ({Count} window(s))", _app?.Name, _thumbs.Count);
        Opened?.Invoke(this, EventArgs.Empty);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        DetachThumbnails();
        StopFollowing();
        Watch(null);
        Closed?.Invoke(this, EventArgs.Empty);
    }

    private void AttachThumbnails()
    {
        if (Source is not { } source)
        {
            return;
        }

        foreach (var thumb in _thumbs)
        {
            thumb.Attach(source.Handle);
        }

        UpdateThumbnails();
    }

    private void DetachThumbnails()
    {
        foreach (var thumb in _thumbs)
        {
            thumb.Detach();
        }
    }

    /// <summary>Puts each thumbnail over its place in the card (DWM wants client pixels).</summary>
    private void UpdateThumbnails()
    {
        if (_thumbs.Count == 0 || Source is not { RootVisual: { } root, CompositionTarget: { } composition })
        {
            return;
        }

        var toDevice = composition.TransformToDevice;
        var opacity = (byte)Math.Round(Math.Clamp(_card.Opacity, 0, 1) * 255);
        foreach (var thumb in _thumbs)
        {
            thumb.Place(root, toDevice, opacity);
        }
    }

    /// <summary>Tracks the card on every frame for a while (it slides in).</summary>
    private void Follow(TimeSpan duration)
    {
        _followUntil = Environment.TickCount64 + (long)duration.TotalMilliseconds;
        if (!_rendering && IsOpen)
        {
            _rendering = true;
            CompositionTarget.Rendering += OnRendering;
        }
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        UpdateThumbnails();
        if (Environment.TickCount64 > _followUntil)
        {
            StopFollowing();
        }
    }

    private void StopFollowing()
    {
        if (_rendering)
        {
            _rendering = false;
            CompositionTarget.Rendering -= OnRendering;
        }
    }

    /// <summary>One window's card: header (icon, title, close) and the thumbnail's place.</summary>
    private sealed class Thumb
    {
        public const double Padding = 6;

        private readonly TextBlock _title;
        private readonly Border _host;
        private readonly double _maxWidth;
        private readonly double _maxHeight;
        private readonly string _fallbackTitle;
        private DwmThumbnail? _thumbnail;
        private PixelRect _placed;
        private byte _opacity;

        public Thumb(TopLevelWindow window, ImageSource? icon, double maxWidth, double maxHeight, string fallbackTitle)
        {
            Window = window;
            _maxWidth = maxWidth;
            _maxHeight = maxHeight;
            _fallbackTitle = fallbackTitle;

            var header = new Grid { Height = 22, Margin = new Thickness(0, 0, 0, 6) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition());
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (icon is not null)
            {
                var image = new Image { Source = icon, Width = 16, Height = 16, Margin = new Thickness(2, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                header.Children.Add(image);
            }

            _title = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12 };
            Grid.SetColumn(_title, 1);
            header.Children.Add(_title);

            var close = new Button
            {
                Width = 22,
                Height = 20,
                Margin = new Thickness(4, 0, -2, 0),
                Visibility = Visibility.Hidden,
                ToolTip = "Fermer la fenêtre",
                Content = new TextBlock { Text = "", FontSize = 9 },
            };
            close.SetResourceReference(FrameworkElement.StyleProperty, "IconButton");
            ((TextBlock)close.Content).SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
            AutomationProperties.SetName(close, "Fermer la fenêtre");
            close.Click += (_, _) => CloseRequested?.Invoke(this, EventArgs.Empty);
            Grid.SetColumn(close, 2);
            header.Children.Add(close);

            // Where DWM draws the window; the tint shows until (or if never) it does.
            _host = new Border { Width = maxWidth, Height = maxHeight, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Center };
            _host.SetResourceReference(Border.BackgroundProperty, "Popup.Hover");

            var content = new StackPanel { Width = maxWidth };
            content.Children.Add(header);
            content.Children.Add(_host);

            Root = new Border
            {
                Child = content,
                Padding = new Thickness(Padding),
                CornerRadius = new CornerRadius(6),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
            };
            AutomationProperties.SetName(Root, window.Title);
            Root.MouseEnter += (_, _) =>
            {
                Root.SetResourceReference(Border.BackgroundProperty, "Popup.Hover");
                close.Visibility = Visibility.Visible;
            };
            Root.MouseLeave += (_, _) =>
            {
                Root.Background = Brushes.Transparent;
                close.Visibility = Visibility.Hidden;
            };
            Root.MouseLeftButtonUp += (_, e) =>
            {
                if (!close.IsMouseOver)
                {
                    e.Handled = true;
                    Activate?.Invoke(this, EventArgs.Empty);
                }
            };

            SetWindow(window);
        }

        public event EventHandler? Activate;

        public event EventHandler? CloseRequested;

        public Border Root { get; }

        public TopLevelWindow Window { get; private set; }

        public void SetWindow(TopLevelWindow window)
        {
            Window = window;
            _title.Text = string.IsNullOrWhiteSpace(window.Title) ? _fallbackTitle : window.Title;
            AutomationProperties.SetName(Root, _title.Text);
        }

        /// <summary>Registers the thumbnail in <paramref name="destination"/> and sizes its place to the window's shape.</summary>
        public void Attach(nint destination)
        {
            Detach();
            _thumbnail = DwmThumbnail.Create(destination, Window.Handle);
            if (_thumbnail is not null)
            {
                Fit(_thumbnail);
                _host.Background = Brushes.Transparent;
            }
        }

        /// <summary>Sizes the thumbnail's place before the card shows, through a throwaway thumbnail in <paramref name="owner"/>.</summary>
        public void Measure(nint owner)
        {
            using var probe = DwmThumbnail.Create(owner, Window.Handle);
            if (probe is not null)
            {
                Fit(probe);
            }
        }

        private void Fit(DwmThumbnail thumbnail)
        {
            if (thumbnail.SourceSize is not { } size)
            {
                return;
            }

            var scale = Math.Min(_maxWidth / size.Width, _maxHeight / size.Height);
            _host.Width = Math.Max(1, Math.Round(size.Width * scale));
            _host.Height = Math.Max(1, Math.Round(size.Height * scale));
        }

        public void Detach()
        {
            _thumbnail?.Dispose();
            _thumbnail = null;
            _placed = default;
            _opacity = 0;
            _host.SetResourceReference(Border.BackgroundProperty, "Popup.Hover");
        }

        public void Place(Visual root, Matrix toDevice, byte opacity)
        {
            if (_thumbnail is null || !_host.IsVisible || !_host.IsDescendantOf(root))
            {
                return;
            }

            var bounds = _host.TransformToAncestor(root).TransformBounds(new Rect(_host.RenderSize));
            var topLeft = toDevice.Transform(bounds.TopLeft);
            var bottomRight = toDevice.Transform(bounds.BottomRight);
            var rect = new PixelRect((int)Math.Round(topLeft.X), (int)Math.Round(topLeft.Y), (int)Math.Round(bottomRight.X), (int)Math.Round(bottomRight.Y));
            if (rect == _placed && opacity == _opacity)
            {
                return;
            }

            _placed = rect;
            _opacity = opacity;
            _thumbnail.Update(rect, opacity);
        }
    }
}
