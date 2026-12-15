using System.Windows;
using System.Windows.Media;
using Microsoft.Extensions.Logging;
using WacUI.Core.Theme;

namespace WacUI.Themes;

/// <summary>
/// Pushes the Windows theme into the application brushes (DynamicResource) and tells
/// windows whether they should use the Acrylic backdrop.
/// </summary>
public sealed class ThemeManager
{
    private readonly IThemeService _themeService;
    private readonly ILogger<ThemeManager> _logger;

    public ThemeManager(IThemeService themeService, ILogger<ThemeManager> logger)
    {
        _themeService = themeService;
        _logger = logger;
        _themeService.Changed += (_, snapshot) =>
            Application.Current?.Dispatcher.BeginInvoke(new Action(() => Apply(snapshot)));
    }

    public ThemeSnapshot Current => _themeService.Current;

    /// <summary>Raised on the UI thread after the brushes were updated.</summary>
    public event EventHandler<ThemeSnapshot>? Applied;

    public void Initialize() => Apply(_themeService.Current);

    private void Apply(ThemeSnapshot theme)
    {
        var dark = theme.Theme == AppTheme.Dark;
        // No DWM backdrop: the bars are layered windows with a translucent fill (the Dock look),
        // near-opaque when the user turned transparency effects off.
        var translucent = theme.TransparencyEnabled;
        var resources = Application.Current.Resources;

        Set(resources, "Bar.Background", dark
            ? (translucent ? 0xB8262626u : 0xF2262626u)
            : (translucent ? 0xB8F4F4F4u : 0xF2F4F4F4u));
        Set(resources, "Bar.Foreground", dark ? 0xFFFFFFFFu : 0xE6000000u);
        Set(resources, "Bar.Hover", dark ? 0x26FFFFFFu : 0x1A000000u);
        Set(resources, "Bar.Pressed", dark ? 0x3DFFFFFFu : 0x2E000000u);

        Set(resources, "Dialog.Background", dark
            ? (translucent ? 0x8C202020u : 0xFF2B2B2Bu)
            : (translucent ? 0xA6F3F3F3u : 0xFFF6F6F6u));
        Set(resources, "Popup.Background", dark ? 0xFA2B2B2Bu : 0xFAF6F6F6u);
        Set(resources, "Popup.Border", dark ? 0x33FFFFFFu : 0x26000000u);
        Set(resources, "Popup.Foreground", dark ? 0xFFFFFFFFu : 0xE6000000u);
        Set(resources, "Popup.Secondary", dark ? 0x99FFFFFFu : 0x8C000000u);
        Set(resources, "Popup.Disabled", dark ? 0x4DFFFFFFu : 0x4D000000u);
        Set(resources, "Popup.Separator", dark ? 0x26FFFFFFu : 0x1F000000u);
        Set(resources, "Popup.Hover", dark ? 0x1FFFFFFFu : 0x14000000u);
        Set(resources, "Popup.Control", dark ? 0x33FFFFFFu : 0x24000000u);

        Set(resources, "Dock.Background", dark
            ? (translucent ? 0xB8262626u : 0xF2262626u)
            : (translucent ? 0xB8F4F4F4u : 0xF2F4F4F4u));
        Set(resources, "Launchpad.Background", dark
            ? (translucent ? 0xF0262626u : 0xFA262626u)
            : (translucent ? 0xF0F4F4F4u : 0xFAF4F4F4u));
        // Windows with a lot of text (settings): opaque, for reading.
        Set(resources, "Window.Background", dark ? 0xFF242424u : 0xFFF3F3F3u);

        var accent = theme.AccentArgb | 0xFF000000u;
        Set(resources, "Accent", accent);
        Set(resources, "Accent.Foreground", IsLight(accent) ? 0xFF000000u : 0xFFFFFFFFu);

        _logger.LogDebug("Theme applied: {Theme}", theme);
        Applied?.Invoke(this, theme);
    }

    private static void Set(ResourceDictionary resources, string key, uint argb)
    {
        var brush = new SolidColorBrush(Color.FromArgb(
            (byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
        brush.Freeze();
        resources[key] = brush;
    }

    // Relative luminance (sRGB approximation) to pick black or white text on the accent.
    private static bool IsLight(uint argb)
    {
        var r = (byte)(argb >> 16) / 255.0;
        var g = (byte)(argb >> 8) / 255.0;
        var b = (byte)argb / 255.0;
        return (0.2126 * r) + (0.7152 * g) + (0.0722 * b) > 0.6;
    }
}
