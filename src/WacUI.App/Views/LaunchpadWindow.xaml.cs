using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using WacUI.Interop;
using WacUI.Themes;
using WacUI.ViewModels;

namespace WacUI.Views;

/// <summary>
/// Panel with every Start menu app and a search field, opened from the Dock and anchored just
/// above it, like the Windows 11 Start menu. Closes on Esc, launching an app or switching away
/// (a click anywhere outside).
/// </summary>
public partial class LaunchpadWindow : Window
{
    // Layout, in DIP.
    private const double TileWidth = 108;
    private const int Columns = 6;
    private const double ChromeWidth = 20 + 20 + 2; // margins and border (the scroll bar is hidden: wheel scrolling)
    private const double PanelHeight = 620;
    private const double GapAboveAnchor = 10;
    private const double ScreenMargin = 12;
    private const double SlideDistance = 16;

    private static readonly Duration OpenDuration = new(TimeSpan.FromMilliseconds(200));
    private static readonly Duration CloseDuration = new(TimeSpan.FromMilliseconds(160));

    /// <summary>
    /// Clicking the Dock button while the panel is open first deactivates the panel (it closes),
    /// then delivers the click: a toggle this soon after that closing must not reopen it.
    /// </summary>
    private static readonly TimeSpan ReopenGuard = TimeSpan.FromMilliseconds(400);

    private readonly LaunchpadViewModel _vm;
    private readonly ILogger<LaunchpadWindow> _logger;
    private readonly GlassSurface _glass;
    private nint _hwnd;
    private bool _closing;
    private int _openings;
    private DateTime _deactivatedAtUtc = DateTime.MinValue;

    public LaunchpadWindow(LaunchpadViewModel vm, ILogger<LaunchpadWindow> logger)
    {
        InitializeComponent();
        _glass = Glass.Attach(Panel, WindowCorners.Round);
        _vm = vm;
        _logger = logger;
        DataContext = vm;
        AppGrid.Width = Columns * TileWidth;

        SourceInitialized += OnSourceInitialized;
        Deactivated += (_, _) =>
        {
            if (IsOpen)
            {
                _deactivatedAtUtc = DateTime.UtcNow;
            }

            CloseLaunchpad("switched away");
        };
        PreviewKeyDown += OnKeyDown;
        SearchBox.TextChanged += (_, _) =>
            Placeholder.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public bool IsOpen => IsVisible && !_closing;

    /// <summary>Opens the panel on <paramref name="monitor"/>, its bottom edge just above <paramref name="anchorTop"/> (physical pixels).</summary>
    public void Toggle(MonitorDescription monitor, int anchorTop)
    {
        if (IsOpen)
        {
            CloseLaunchpad("toggled");
        }
        else if (DateTime.UtcNow - _deactivatedAtUtc < ReopenGuard)
        {
            // The click on the Dock button already closed it (deactivation).
            _logger.LogDebug("Launchpad toggle ignored: just closed by the same click");
        }
        else
        {
            Open(monitor, anchorTop);
        }
    }

    private void Open(MonitorDescription monitor, int anchorTop)
    {
        _closing = false;
        // Hidden until the first frame is drawn: laying out the whole grid takes a moment, and
        // an animation started now would skip most of its frames.
        _glass.IsSuspended = true;
        Panel.BeginAnimation(OpacityProperty, null);
        Panel.Opacity = 0;
        if (_hwnd == 0)
        {
            // Creates the window (SourceInitialized) without showing it, so it can be placed first.
            new WindowInteropHelper(this).EnsureHandle();
        }

        var rect = Placement(monitor, anchorTop);
        ShellWindowStyles.PlaceTopmost(_hwnd, rect);
        Show();
        // Placed again once shown: moving to a monitor with another scale resizes the window.
        ShellWindowStyles.PlaceTopmost(_hwnd, rect);
        Activate();
        SearchBox.Focus();
        Scroller.ScrollToTop();

        var opening = ++_openings;
        Dispatcher.BeginInvoke(() =>
        {
            if (opening != _openings || !IsOpen)
            {
                return;
            }

            _glass.IsSuspended = false;
            Animate(OpacityProperty, Panel, 0, 1, OpenDuration);
            _glass.Follow(OpenDuration.TimeSpan + TimeSpan.FromMilliseconds(80)); // the panel slides up
            Animate(TranslateTransform.YProperty, PanelOffset, SlideDistance, 0, OpenDuration);
        }, DispatcherPriority.Background); // after the first layout and render

        _logger.LogDebug("Launchpad opened at {Rect} on {Monitor}", rect, monitor.DeviceName);
        _ = _vm.OpenAsync();
    }

    public void CloseLaunchpad(string reason)
    {
        if (!IsVisible || _closing)
        {
            return;
        }

        _closing = true;
        // The panel fades out quickly: the material goes at once rather than outliving it.
        _glass.IsSuspended = true;
        _logger.LogDebug("Launchpad closed ({Reason})", reason);
        Animate(OpacityProperty, Panel, Panel.Opacity, 0, CloseDuration, () =>
        {
            if (_closing)
            {
                Hide();
                _closing = false;
            }
        });
        Animate(TranslateTransform.YProperty, PanelOffset, PanelOffset.Y, SlideDistance / 2, CloseDuration);
    }

    /// <summary>Centred on the monitor, above the anchor (the Dock), never off screen.</summary>
    private static PixelRect Placement(MonitorDescription monitor, int anchorTop)
    {
        var scale = monitor.Dpi / 96.0;
        int Px(double dip) => (int)Math.Round(dip * scale);

        var bounds = monitor.Bounds;
        var width = Px((Columns * TileWidth) + ChromeWidth);
        var bottom = Math.Clamp(anchorTop - Px(GapAboveAnchor), bounds.Top + Px(200), bounds.Bottom - Px(ScreenMargin));
        var top = Math.Max(bounds.Top + Px(40), bottom - Px(PanelHeight));
        var left = bounds.Left + ((bounds.Width - width) / 2);
        return new PixelRect(left, top, left + width, bottom);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        // Activatable (keyboard for the search) but no Alt+Tab entry.
        ShellWindowStyles.Apply(_hwnd, noActivate: false);
        // Drawn by the CPU: a large per-pixel transparent window rendered by the GPU is copied
        // back to memory on every frame, which made the animations drop to a few frames per
        // second (measured: 50 to 135 ms a frame on a virtual GPU, 16 to 34 ms in software).
        HwndSource.FromHwnd(_hwnd).CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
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

    private void OnTileClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LaunchpadItemViewModel item } && _vm.Launch(item))
        {
            CloseLaunchpad("launched an app");
        }
    }

    /// <summary>
    /// Right-click on an app: Open, Keep in Dock or Remove from Dock, Run as administrator,
    /// Open file location and Uninstall, each only when it applies to the app (as in the Start
    /// menu). The panel stays open while the menu is, and for Dock changes.
    /// </summary>
    private void OnTileRightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: LaunchpadItemViewModel item } tile)
        {
            return;
        }

        OpenMenu(item, tile, atPointer: true);
        e.Handled = true;
    }

#if DEBUG
    /// <summary>Debug (--open-launchpad-menu=name): the context menu of the first app whose name contains <paramref name="name"/>.</summary>
    public void OpenMenuFor(string name)
    {
        var item = _vm.Items.FirstOrDefault(i => i.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
        if (item is null || AppGrid.ItemContainerGenerator.ContainerFromItem(item) is not FrameworkElement tile)
        {
            _logger.LogWarning("Launchpad menu: no app named like {Name}", name);
            return;
        }

        tile.BringIntoView();
        OpenMenu(item, tile, atPointer: false);
    }
#endif

    private void OpenMenu(LaunchpadItemViewModel item, FrameworkElement tile, bool atPointer)
    {
        var menu = ShellMenus.Create(item.Name);
        menu.Items.Add(ShellMenus.Entry("Ouvrir", () =>
        {
            if (_vm.Launch(item))
            {
                CloseLaunchpad("launched an app");
            }
        }));
        if (_vm.PinFor(item) is not null)
        {
            menu.Items.Add(ShellMenus.Entry(_vm.IsInDock(item) ? "Retirer du Dock" : "Garder dans le Dock", () => _vm.ToggleDock(item)));
        }

        if (_vm.CanRunAsAdministrator(item))
        {
            menu.Items.Add(ShellMenus.Entry("Exécuter en tant qu'administrateur", () =>
            {
                CloseLaunchpad("run as administrator"); // the consent prompt takes the screen
                _vm.RunAsAdministrator(item);
            }));
        }

        if (_vm.CanOpenFileLocation(item))
        {
            menu.Items.Add(ShellMenus.Entry("Ouvrir l'emplacement du fichier", () =>
            {
                CloseLaunchpad("opened the file location");
                _vm.OpenFileLocation(item);
            }));
        }

        if (_vm.CanUninstall(item))
        {
            menu.Items.Add(new System.Windows.Controls.Separator());
            menu.Items.Add(ShellMenus.Entry("Désinstaller…", () =>
            {
                CloseLaunchpad("uninstall"); // the confirmation would close it anyway (deactivation)
                _ = _vm.UninstallAsync(item);
            }));
        }

        menu.PlacementTarget = tile;
        menu.Placement = atPointer ? System.Windows.Controls.Primitives.PlacementMode.MousePoint : System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.Opened += (_, _) => Motion.Appear(menu, -Motion.Slide);
        menu.IsOpen = true;
        _logger.LogDebug("Launchpad menu opened for {Name}", item.Name);
    }

    private static void Animate(DependencyProperty property, IAnimatable element, double from, double to, Duration duration, Action? completed = null)
    {
        var animation = new DoubleAnimation(from, to, duration) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        if (completed is not null)
        {
            // Subscribe before starting: the clock copies the handlers when the animation begins.
            animation.Completed += (_, _) => completed();
        }

        element.BeginAnimation(property, animation);
    }
}
