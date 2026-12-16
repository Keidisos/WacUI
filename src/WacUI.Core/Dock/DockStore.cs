using System.Text.Json;
using Microsoft.Extensions.Logging;
using WacUI.Interop;

namespace WacUI.Core.Dock;

/// <summary>Loads and saves %LOCALAPPDATA%\WacUI\dock.json (atomic writes).</summary>
public sealed class DockStore(string path, ILogger<DockStore> logger)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    public string FilePath => path;

    public DockLayout Load()
    {
        if (!File.Exists(path))
        {
            return new DockLayout();
        }

        try
        {
            var layout = JsonSerializer.Deserialize<DockLayout>(File.ReadAllText(path), Options) ?? new DockLayout();
            layout.Pinned = layout.Pinned
                .Where(p => !string.IsNullOrWhiteSpace(p.Name) && !string.IsNullOrWhiteSpace(p.LaunchPath))
                .ToList();
            layout.Stacks = layout.Stacks?
                .Where(s => s is not null && !string.IsNullOrWhiteSpace(s.Path))
                .ToList();
            return layout;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Keep the broken file for inspection; start from the taskbar again.
            logger.LogWarning(ex, "Invalid {Path}: kept as .invalid, Dock reset", path);
            TryCopy(path, path + ".invalid");
            return new DockLayout();
        }
    }

    public void Save(DockLayout layout)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(layout, Options));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not save {Path}", path);
        }
    }

    private static void TryCopy(string from, string to)
    {
        try
        {
            File.Copy(from, to, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>First-launch import of the apps pinned to the Windows taskbar.</summary>
public static class TaskbarPins
{
    public static string Folder => Environment.ExpandEnvironmentVariables(
        @"%APPDATA%\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");

    /// <summary>
    /// One pin per .lnk in <paramref name="folder"/>, oldest first (close to the taskbar order).
    /// <paramref name="readLink"/> resolves a shortcut (ShellItems.TryReadLink in production).
    /// </summary>
    public static IReadOnlyList<PinnedApp> Import(string folder, Func<string, ShellLinkInfo?> readLink)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        return new DirectoryInfo(folder)
            .EnumerateFiles("*.lnk")
            .OrderBy(f => f.CreationTimeUtc)
            .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .Select(f => FromShortcut(f.FullName, readLink(f.FullName)))
            .Where(p => !p.Key.IsEmpty)
            .ToArray();
    }

    public static PinnedApp FromShortcut(string lnkPath, ShellLinkInfo? info) => new(
        Name: Path.GetFileNameWithoutExtension(lnkPath),
        LaunchPath: lnkPath,
        TargetPath: IsExecutable(info?.TargetPath) ? info!.TargetPath : null,
        AppUserModelId: info?.AppUserModelId);

    public static PinnedApp FromExecutable(string exePath, string name) => new(name, exePath, TargetPath: exePath);

    private static bool IsExecutable(string? path) =>
        path is not null && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
}
