using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace WacUI.Core.Settings;

/// <summary>
/// Loads and saves <see cref="AppSettings"/> as JSON. A missing file is created with
/// defaults; an unreadable file is kept aside (.invalid) and defaults are used.
/// </summary>
public sealed class SettingsStore(string filePath, ILogger<SettingsStore> logger)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
    };

    public string FilePath { get; } = filePath;

    public AppSettings Load()
    {
        if (!File.Exists(FilePath))
        {
            var defaults = new AppSettings();
            Save(defaults);
            logger.LogInformation("Created default settings at {Path}", FilePath);
            return defaults;
        }

        try
        {
            var json = File.ReadAllText(FilePath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            settings.Clock ??= new ClockSettings();
            settings.TopBar ??= new TopBarSettings();
            settings.Dock ??= new DockSettings();
            settings.Taskbar ??= new TaskbarSettings();
            settings.Appearance ??= new AppearanceSettings();
            settings.Appearance.BlurIntensity = AppearanceSettings.Clamp(settings.Appearance.BlurIntensity);
            settings.Appearance.TintOpacity = AppearanceSettings.Clamp(settings.Appearance.TintOpacity);
            logger.LogInformation("Loaded settings from {Path}", FilePath);
            return settings;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Settings file {Path} is unreadable; using defaults", FilePath);
            TryKeepInvalidCopy();
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);

        // Write to a temp file first so a crash never leaves a truncated settings file.
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions));
        File.Move(temp, FilePath, overwrite: true);
    }

    private void TryKeepInvalidCopy()
    {
        try
        {
            File.Copy(FilePath, FilePath + ".invalid", overwrite: true);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Could not keep a copy of the invalid settings file");
        }
    }
}
