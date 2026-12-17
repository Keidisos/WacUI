using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using WacUI.Core.Theme;
using WacUI.Interop;

namespace WacUI.Themes;

/// <summary>
/// The glass look of WacUI: the Windows Acrylic material (<see cref="GlassBackdrop"/>) under
/// the Dock shelf, the TopBar, its menus and the Launchpad, with a light rim and sheen drawn
/// by the surfaces themselves (Theme brushes). Off when the user turned transparency effects
/// off or when Windows cannot draw the material: the surfaces are then near-opaque.
/// Use on the UI thread.
/// </summary>
public static class Glass
{
    private static readonly HashSet<GlassSurface> s_surfaces = [];
    private static bool? s_supported;

    /// <summary>The material is drawn under the surfaces.</summary>
    public static bool IsEnabled { get; private set; }

    public static bool IsDark { get; private set; }

    /// <summary>How strongly the material covers the desktop (blur intensity setting), 0 to 255.</summary>
    public static byte Strength { get; private set; } = 255;

    /// <summary>Windows draws the Acrylic material (probed once with a hidden window).</summary>
    public static bool IsSupported
    {
        get
        {
            if (s_supported is null)
            {
                try
                {
                    using var probe = new GlassBackdrop(dark: true, WindowCorners.Round);
                    s_supported = probe.IsSupported;
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    s_supported = false;
                }
            }

            return s_supported.Value;
        }
    }

    /// <summary>Theme or appearance changed (ThemeManager): updates every surface.</summary>
    /// <param name="blurIntensity">Blur intensity setting, in percent.</param>
    internal static void Apply(bool enabled, bool dark, int blurIntensity)
    {
        IsEnabled = enabled;
        IsDark = dark;
        Strength = GlassStrength.FromPercent(blurIntensity);
        foreach (var surface in s_surfaces.ToArray())
        {
            surface.Refresh(restack: true);
        }
    }

    /// <summary>Glass under <paramref name="element"/> (part of a WacUI window) for as long as the surface lives.</summary>
    public static GlassSurface Attach(FrameworkElement element, WindowCorners corners) => new(element, corners);

    /// <summary>Glass under the card of <paramref name="popup"/> while it is open.</summary>
    public static void Attach(Popup popup)
    {
        GlassSurface? glass = null;
        popup.Opened += (_, _) =>
        {
            glass?.Dispose();
            if (popup.Child is FrameworkElement card)
            {
                glass = new GlassSurface(card, WindowCorners.Round);
                glass.Follow(Motion.PopupDuration.TimeSpan + TimeSpan.FromMilliseconds(80)); // the card slides in
            }
        };
        popup.Closed += (_, _) =>
        {
            glass?.Dispose();
            glass = null;
        };
    }

    /// <summary>Glass under a context menu (its template card) while it is open.</summary>
    public static void Attach(ContextMenu menu)
    {
        GlassSurface? glass = null;
        menu.Opened += (_, _) =>
        {
            glass?.Dispose();
            var card = VisualTreeHelper.GetChildrenCount(menu) > 0 && VisualTreeHelper.GetChild(menu, 0) is FrameworkElement child ? child : menu;
            glass = new GlassSurface(card, WindowCorners.Round);
            glass.Follow(Motion.PopupDuration.TimeSpan + TimeSpan.FromMilliseconds(80));
        };
        menu.Closed += (_, _) =>
        {
            glass?.Dispose();
            glass = null;
        };
    }

    internal static void Register(GlassSurface surface) => s_surfaces.Add(surface);

    internal static void Unregister(GlassSurface surface) => s_surfaces.Remove(surface);
}

/// <summary>
/// Keeps a <see cref="GlassBackdrop"/> exactly under one element of a WacUI window: it follows
/// the window (moves, auto-hide slide, Z order, shown or hidden) and the element's layout.
/// </summary>
public sealed class GlassSurface : IDisposable
{
    private const int WM_WINDOWPOSCHANGED = 0x0047;

    private readonly FrameworkElement _element;
    private readonly WindowCorners _corners;
    private HwndSource? _source;
    private GlassBackdrop? _backdrop;
    private bool _backdropDark;
    private bool _suspended;
    private bool _disposed;
    private bool _rendering;
    private long _followUntil;

    internal GlassSurface(FrameworkElement element, WindowCorners corners)
    {
        _element = element;
        _corners = corners;
        Glass.Register(this);
        _element.LayoutUpdated += OnLayoutUpdated;
        _element.IsVisibleChanged += OnIsVisibleChanged;
        PresentationSource.AddSourceChangedHandler(_element, OnSourceChanged);
        Connect(PresentationSource.FromVisual(_element) as HwndSource);
    }

    /// <summary>Hides the material for now (e.g. while a panel fades out), without forgetting the surface.</summary>
    public bool IsSuspended
    {
        get => _suspended;
        set
        {
            _suspended = value;
            Refresh(restack: true);
        }
    }

    /// <summary>Tracks the element on every frame for a while (an opening animation that moves it).</summary>
    public void Follow(TimeSpan duration)
    {
        _followUntil = Environment.TickCount64 + (long)duration.TotalMilliseconds;
        if (!_rendering && !_disposed)
        {
            _rendering = true;
            CompositionTarget.Rendering += OnRendering;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Glass.Unregister(this);
        _element.LayoutUpdated -= OnLayoutUpdated;
        _element.IsVisibleChanged -= OnIsVisibleChanged;
        PresentationSource.RemoveSourceChangedHandler(_element, OnSourceChanged);
        StopFollowing();
        _source?.RemoveHook(Hook);
        _source = null;
        _backdrop?.Dispose();
        _backdrop = null;
    }

    /// <summary>Places the material under the element, or hides it; <paramref name="restack"/> also puts it back right below the window.</summary>
    internal void Refresh(bool restack)
    {
        if (_disposed)
        {
            return;
        }

        if (!Glass.IsEnabled || _suspended || _source is not { IsDisposed: false } source || source.RootVisual is null
            || !TopLevelWindows.IsVisible(source.Handle) || !_element.IsVisible || _element.ActualWidth < 1 || _element.ActualHeight < 1)
        {
            _backdrop?.Hide();
            return;
        }

        if (Bounds(source) is not { } rect)
        {
            _backdrop?.Hide();
            return;
        }

        if (_backdrop is null)
        {
            _backdrop = new GlassBackdrop(Glass.IsDark, _corners);
            _backdropDark = Glass.IsDark;
        }
        else if (_backdropDark != Glass.IsDark)
        {
            _backdrop.SetDark(Glass.IsDark);
            _backdropDark = Glass.IsDark;
        }

        _backdrop.SetStrength(Glass.Strength);
        _backdrop.Show(rect, source.Handle, restack);
    }

    /// <summary>The element's rectangle on screen, in physical pixels (render transforms included).</summary>
    private PixelRect? Bounds(HwndSource source)
    {
        try
        {
            var bounds = _element.TransformToAncestor(source.RootVisual).TransformBounds(new Rect(_element.RenderSize));
            var toDevice = source.CompositionTarget.TransformToDevice;
            var window = WindowInfo.GetWindowRect(source.Handle);
            return new PixelRect(
                window.Left + (int)Math.Round(bounds.Left * toDevice.M11),
                window.Top + (int)Math.Round(bounds.Top * toDevice.M22),
                window.Left + (int)Math.Round(bounds.Right * toDevice.M11),
                window.Top + (int)Math.Round(bounds.Bottom * toDevice.M22));
        }
        catch (InvalidOperationException)
        {
            return null; // the element left the window
        }
    }

    private void Connect(HwndSource? source)
    {
        if (ReferenceEquals(source, _source))
        {
            return;
        }

        _source?.RemoveHook(Hook);
        _source = source;
        _source?.AddHook(Hook);
        Refresh(restack: true);
    }

    private void OnSourceChanged(object sender, SourceChangedEventArgs e) => Connect(e.NewSource as HwndSource);

    private nint Hook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WM_WINDOWPOSCHANGED)
        {
            // Moved (auto-hide slide), shown, hidden or raised: follow, and stay right below.
            Refresh(restack: true);
        }

        return 0;
    }

    private void OnLayoutUpdated(object? sender, EventArgs e) => Refresh(restack: false);

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => Refresh(restack: true);

    private void OnRendering(object? sender, EventArgs e)
    {
        Refresh(restack: false);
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
}
