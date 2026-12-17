using System.Windows;
using System.Windows.Media;
using Microsoft.Extensions.Logging;
using WacUI.Core.Settings;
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
    private int _blurIntensity;
    private int _tintOpacity;

    public ThemeManager(IThemeService themeService, AppSettings settings, ILogger<ThemeManager> logger)
    {
        _themeService = themeService;
        _logger = logger;
        _blurIntensity = settings.Appearance.BlurIntensity;
        _tintOpacity = settings.Appearance.TintOpacity;
        _themeService.Changed += (_, snapshot) =>
            Application.Current?.Dispatcher.BeginInvoke(new Action(() => Apply(snapshot)));
    }

    public ThemeSnapshot Current => _themeService.Current;

    /// <summary>Raised on the UI thread after the brushes were updated.</summary>
    public event EventHandler<ThemeSnapshot>? Applied;

    public void Initialize() => Apply(_themeService.Current);

    /// <summary>
    /// New blur intensity and tint opacity (settings, or their preview while a slider moves):
    /// the brushes and the backdrops are updated in place. UI thread.
    /// </summary>
    public void ApplyAppearance(int blurIntensity, int tintOpacity)
    {
        blurIntensity = AppearanceSettings.Clamp(blurIntensity);
        tintOpacity = AppearanceSettings.Clamp(tintOpacity);
        if (blurIntensity == _blurIntensity && tintOpacity == _tintOpacity)
        {
            // Already shown by the live preview: the save that follows changes nothing.
            return;
        }

        _blurIntensity = blurIntensity;
        _tintOpacity = tintOpacity;
        Apply(_themeService.Current);
    }

    private void Apply(ThemeSnapshot theme)
    {
        var dark = theme.Theme == AppTheme.Dark;
        // Glass: the Windows Acrylic material under the bars, menus and Launchpad (Glass), with
        // a light tint, a sheen and a bright rim drawn on top. Without it (transparency effects
        // off, or Windows cannot draw the material): near-opaque fills, as before.
        var translucent = theme.TransparencyEnabled;
        var glass = translucent && Glass.IsSupported;
        var resources = Application.Current.Resources;

        if (glass)
        {
            // The tint opacity setting lays a fill in the theme's colours over these (GlassTint).
            var fill = dark ? GlassTint.DarkFill : GlassTint.LightFill;
            uint Tint(uint argb) => GlassTint.Blend(argb, fill, _tintOpacity);
            uint[] Tints(uint[] stops) => Array.ConvertAll(stops, Tint);

            // Dark: a faint white sheen at the top over the material; light: a milky veil.
            // Kept faint (more transparency): Windows already tints the material. Never fully
            // transparent: a layered window lets clicks through its fully transparent pixels.
            Set(resources, "Bar.Background", Tint(dark ? 0x03000000u : 0x14FFFFFFu));
            Gradient(resources, "Dock.Background", Tints(dark ? [0x14FFFFFFu, 0x03FFFFFFu] : [0x59FFFFFFu, 0x26FFFFFFu]));
            Gradient(resources, "Popup.Background", Tints(dark ? [0x0FFFFFFFu, 0x03FFFFFFu] : [0x66FFFFFFu, 0x38FFFFFFu]));
            Gradient(resources, "Launchpad.Background", Tints(dark ? [0x0FFFFFFFu, 0x03FFFFFFu] : [0x66FFFFFFu, 0x38FFFFFFu]));
            // Light catching the edge: bright on top, faint on the sides, a softer glint at the bottom.
            Gradient(resources, "Glass.Rim", dark ? [0x8CFFFFFFu, 0x1FFFFFFFu, 0x40FFFFFFu] : [0xF2FFFFFFu, 0x59FFFFFFu, 0xA6FFFFFFu]);
            resources["Popup.Effect"] = null; // Windows draws the shadow of the material
        }
        else
        {
            Set(resources, "Bar.Background", dark
                ? (translucent ? 0xB8262626u : 0xF2262626u)
                : (translucent ? 0xB8F4F4F4u : 0xF2F4F4F4u));
            Set(resources, "Dock.Background", dark
                ? (translucent ? 0xB8262626u : 0xF2262626u)
                : (translucent ? 0xB8F4F4F4u : 0xF2F4F4F4u));
            Set(resources, "Popup.Background", dark ? 0xFA2B2B2Bu : 0xFAF6F6F6u);
            Set(resources, "Launchpad.Background", dark
                ? (translucent ? 0xF0262626u : 0xFA262626u)
                : (translucent ? 0xF0F4F4F4u : 0xFAF4F4F4u));
            Set(resources, "Glass.Rim", dark ? 0x33FFFFFFu : 0x26000000u);
            resources["Popup.Effect"] = PopupShadow;
        }

        Set(resources, "Bar.Foreground", dark ? 0xFFFFFFFFu : 0xE6000000u);
        Set(resources, "Bar.Hover", dark ? 0x26FFFFFFu : 0x1A000000u);
        Set(resources, "Bar.Pressed", dark ? 0x3DFFFFFFu : 0x2E000000u);

        Set(resources, "Dialog.Background", dark
            ? (translucent ? 0x8C202020u : 0xFF2B2B2Bu)
            : (translucent ? 0xA6F3F3F3u : 0xFFF6F6F6u));
        // Small labels drawn without the material (Dock item names).
        Set(resources, "Label.Background", dark ? 0xFA2B2B2Bu : 0xFAF6F6F6u);
        Set(resources, "Popup.Border", dark ? 0x33FFFFFFu : 0x26000000u);
        Set(resources, "Popup.Foreground", dark ? 0xFFFFFFFFu : 0xE6000000u);
        Set(resources, "Popup.Secondary", dark ? 0x99FFFFFFu : 0x8C000000u);
        Set(resources, "Popup.Disabled", dark ? 0x4DFFFFFFu : 0x4D000000u);
        Set(resources, "Popup.Separator", dark ? 0x26FFFFFFu : 0x1F000000u);
        Set(resources, "Popup.Hover", dark ? 0x1FFFFFFFu : 0x14000000u);
        Set(resources, "Popup.Control", dark ? 0x33FFFFFFu : 0x24000000u);
        // Control centre tiles: a lighter card on the popup, as on macOS.
        Set(resources, "Tile.Background", dark ? 0x17FFFFFFu : 0x73FFFFFFu);
        Set(resources, "Tile.Border", dark ? 0x1FFFFFFFu : 0x1A000000u);
        Set(resources, "Toggle.Off", dark ? 0x2EFFFFFFu : 0x1F000000u);

        // Windows with a lot of text (settings): opaque, for reading.
        Set(resources, "Window.Background", dark ? 0xFF242424u : 0xFFF3F3F3u);

        var accent = theme.AccentArgb | 0xFF000000u;
        Set(resources, "Accent", accent);
        Set(resources, "Accent.Foreground", IsLight(accent) ? 0xFF000000u : 0xFFFFFFFFu);

        _logger.LogDebug("Theme applied: {Theme}, glass {Glass}, blur {Blur} %, tint {Tint} %", theme, glass, _blurIntensity, _tintOpacity);
        Glass.Apply(glass, dark, _blurIntensity);
        Applied?.Invoke(this, theme);
    }

    private static readonly System.Windows.Media.Effects.DropShadowEffect PopupShadow = FreezeShadow();

    private static System.Windows.Media.Effects.DropShadowEffect FreezeShadow()
    {
        var shadow = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, Direction = 270, Opacity = 0.22, ShadowDepth = 4 };
        shadow.Freeze();
        return shadow;
    }

    /// <summary>Vertical gradient through <paramref name="stops"/>, evenly spaced from top to bottom.</summary>
    private static void Gradient(ResourceDictionary resources, string key, uint[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        for (var i = 0; i < stops.Length; i++)
        {
            var argb = stops[i];
            brush.GradientStops.Add(new GradientStop(
                Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb),
                stops.Length == 1 ? 0 : (double)i / (stops.Length - 1)));
        }

        brush.Freeze();
        resources[key] = brush;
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
