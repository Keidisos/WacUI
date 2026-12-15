using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using Windows.UI.ViewManagement;

namespace WacUI.Core.Theme;

public enum AppTheme
{
    Light,
    Dark,
}

/// <param name="AccentArgb">Windows accent colour as 0xAARRGGBB.</param>
/// <param name="TransparencyEnabled">Settings &gt; Personalisation &gt; Colours &gt; Transparency effects.</param>
public sealed record ThemeSnapshot(AppTheme Theme, uint AccentArgb, bool TransparencyEnabled);

public interface IThemeService
{
    ThemeSnapshot Current { get; }

    /// <summary>Raised (on any thread) when the light/dark mode, accent or transparency changes.</summary>
    event EventHandler<ThemeSnapshot>? Changed;
}

/// <summary>Follows the Windows app theme (AppsUseLightTheme), accent colour and transparency setting.</summary>
public sealed class ThemeService : IThemeService, IDisposable
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const uint DefaultAccent = 0xFF0078D4;

    private readonly ILogger<ThemeService> _logger;
    private readonly UISettings _uiSettings = new();
    private readonly object _gate = new();
    private ThemeSnapshot _current;

    public ThemeService(ILogger<ThemeService> logger)
    {
        _logger = logger;
        _current = Read();
        _uiSettings.ColorValuesChanged += OnColorValuesChanged;
        _logger.LogInformation("Theme: {Theme}", _current);
    }

    public ThemeSnapshot Current
    {
        get { lock (_gate) { return _current; } }
    }

    public event EventHandler<ThemeSnapshot>? Changed;

    /// <summary>Re-reads the settings (also called on WM_SETTINGCHANGE by the UI).</summary>
    public void Refresh()
    {
        var next = Read();
        lock (_gate)
        {
            if (next == _current)
            {
                return;
            }
            _current = next;
        }
        _logger.LogInformation("Theme changed: {Theme}", next);
        Changed?.Invoke(this, next);
    }

    private void OnColorValuesChanged(UISettings sender, object args) => Refresh();

    private ThemeSnapshot Read()
    {
        var light = ReadDword("AppsUseLightTheme", 1) != 0;
        var transparency = ReadDword("EnableTransparency", 1) != 0;

        var accent = DefaultAccent;
        try
        {
            var c = _uiSettings.GetColorValue(UIColorType.Accent);
            accent = ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read the accent colour");
        }

        return new ThemeSnapshot(light ? AppTheme.Light : AppTheme.Dark, accent, transparency);
    }

    private static int ReadDword(string name, int fallback)
    {
        using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
        return key?.GetValue(name) is int value ? value : fallback;
    }

    public void Dispose() => _uiSettings.ColorValuesChanged -= OnColorValuesChanged;
}
