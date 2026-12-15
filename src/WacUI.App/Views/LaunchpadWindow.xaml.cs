using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Extensions.Logging;
using WacUI.Interop;
using WacUI.Themes;
using WacUI.ViewModels;

namespace WacUI.Views;

/// <summary>
/// Full-screen grid of every Start menu app with search (macOS Launchpad). Opened from the
/// Dock; closes on Esc, a click on empty space, launching an app or switching away.
/// </summary>
public partial class LaunchpadWindow : Window
{
    private const double TileWidth = 136;
    private const int MaxColumns = 7;

    private static readonly Duration OpenDuration = new(TimeSpan.FromMilliseconds(200));
    private static readonly Duration CloseDuration = new(TimeSpan.FromMilliseconds(140));

    private readonly LaunchpadViewModel _vm;
    private readonly ThemeManager _theme;
    private readonly ILogger<LaunchpadWindow> _logger;
    private nint _hwnd;
    private bool _closing;
    private bool _backgroundPressed;

    public LaunchpadWindow(LaunchpadViewModel vm, ThemeManager theme, ILogger<LaunchpadWindow> logger)
    {
        InitializeComponent();
        _vm = vm;
        _theme = theme;
        _logger = logger;
        DataContext = vm;

        SourceInitialized += OnSourceInitialized;
        Deactivated += (_, _) => CloseLaunchpad("switched away");
        PreviewKeyDown += OnKeyDown;
        PreviewMouseWheel += OnWheel;
        Root.PreviewMouseLeftButtonDown += (_, e) => _backgroundPressed = IsBackground(e.OriginalSource);
        Root.MouseLeftButtonUp += (_, e) =>
        {
            if (_backgroundPressed && IsBackground(e.OriginalSource))
            {
                CloseLaunchpad("click outside the apps");
            }

            _backgroundPressed = false;
        };
        SearchBox.TextChanged += (_, _) =>
            Placeholder.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _theme.Applied += (_, _) => ApplyBackdrop();
    }

    public bool IsOpen => IsVisible && !_closing;

    public void Toggle()
    {
        if (IsOpen)
        {
            CloseLaunchpad("toggled");
        }
        else
        {
            Open();
        }
    }

    public void Open()
    {
        _closing = false;
        Body.BeginAnimation(OpacityProperty, null);
        Tint.BeginAnimation(OpacityProperty, null);

        var monitor = Monitors.GetPrimaryBounds();
        if (_hwnd == 0)
        {
            // Creates the window (SourceInitialized) without showing it, so it can be placed first.
            new WindowInteropHelper(this).EnsureHandle();
        }

        ShellWindowStyles.PlaceTopmost(_hwnd, monitor);
        var scale = Monitors.GetDpi(_hwnd) / 96.0;
        var columns = Math.Clamp((int)((monitor.Width / scale) - 160) / (int)TileWidth, 3, MaxColumns);
        AppGrid.Width = columns * TileWidth;

        Show();
        ShellWindowStyles.PlaceTopmost(_hwnd, monitor);
        Activate();
        SearchBox.Focus();
        Scroller.ScrollToTop();
        Animate(Body, 0, 1, OpenDuration);
        Animate(Tint, 0, 1, OpenDuration);
        var grow = new DoubleAnimation(1.06, 1, OpenDuration) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        BodyScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        BodyScale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);

        _logger.LogDebug("Launchpad opened ({Columns} columns)", columns);
        _ = _vm.OpenAsync();
    }

    public void CloseLaunchpad(string reason)
    {
        if (!IsVisible || _closing)
        {
            return;
        }

        _closing = true;
        _logger.LogDebug("Launchpad closed ({Reason})", reason);
        Animate(Body, Body.Opacity, 0, CloseDuration, () =>
        {
            if (_closing)
            {
                Hide();
                _closing = false;
            }
        });
        Animate(Tint, Tint.Opacity, 0, CloseDuration);
        var shrink = new DoubleAnimation(1, 1.04, CloseDuration);
        BodyScale.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
        BodyScale.BeginAnimation(ScaleTransform.ScaleYProperty, shrink);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        var source = HwndSource.FromHwnd(_hwnd);
        source.CompositionTarget.BackgroundColor = Colors.Transparent;
        source.AddHook(WndProc);
        ShellWindowStyles.Apply(_hwnd, noActivate: false);
        Dwm.SetCorners(_hwnd, WindowCorners.Square);
        Dwm.HideBorder(_hwnd);
        ApplyBackdrop();
    }

    // Blurred desktop behind the grid when transparency effects are on; a dark veil otherwise.
    private void ApplyBackdrop()
    {
        if (_hwnd == 0)
        {
            return;
        }

        Dwm.SetDarkMode(_hwnd, true);
        var acrylic = _theme.Current.TransparencyEnabled && Dwm.TryEnableAcrylic(_hwnd);
        if (!acrylic)
        {
            Dwm.DisableBackdrop(_hwnd);
        }

        if (acrylic)
        {
            ShellWindowStyles.DrawAsActive(_hwnd);
        }

        Tint.Background = new SolidColorBrush(acrylic ? Color.FromArgb(0x73, 0, 0, 0) : Color.FromArgb(0xEE, 0x1C, 0x1C, 0x1E));
    }

    // Keep the Acrylic backdrop in its active (blurred) state: inactive, DWM draws a flat colour.
    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == ShellWindowStyles.WM_NCACTIVATE)
        {
            handled = true;
            return ShellWindowStyles.HandleNcActivate(hwnd, lParam);
        }

        return 0;
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                if (_vm.Query.Length > 0)
                {
                    _vm.Query = string.Empty;
                }
                else
                {
                    CloseLaunchpad("Esc");
                }

                e.Handled = true;
                break;
            case Key.Enter:
                if (_vm.LaunchFirst())
                {
                    CloseLaunchpad("launched the best match");
                }

                e.Handled = true;
                break;
        }
    }

    // Wheel anywhere scrolls the grid (empty space between tiles is not part of the scroller).
    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset - e.Delta);
        e.Handled = true;
    }

    private void OnTileClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LaunchpadItemViewModel item } && _vm.Launch(item))
        {
            CloseLaunchpad("launched an app");
        }
    }

    private bool IsBackground(object source)
    {
        for (var element = source as DependencyObject; element is not null; element = VisualTreeHelper.GetParent(element))
        {
            if (element is Button || ReferenceEquals(element, SearchField))
            {
                return false;
            }

            if (element is not Visual)
            {
                break;
            }
        }

        return true;
    }

    private static void Animate(UIElement element, double from, double to, Duration duration, Action? completed = null)
    {
        var animation = new DoubleAnimation(from, to, duration) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        if (completed is not null)
        {
            // Subscribe before starting: the clock copies the handlers when the animation begins.
            animation.Completed += (_, _) => completed();
        }

        element.BeginAnimation(OpacityProperty, animation);
    }
}
