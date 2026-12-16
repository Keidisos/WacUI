using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WacUI.Core.Launchpad;

/// <summary>An app of the cached catalog.</summary>
/// <param name="Icon">PNG file name in the cache folder; null when the shell gave no icon.</param>
/// <param name="IconStamp">When the icon was extracted (UTC ticks): a new value means a new image.</param>
/// <param name="Target">What a classic app's shortcut starts (program, console…); null for Store apps.</param>
/// <param name="Arguments">Arguments of that shortcut.</param>
/// <param name="Link">The Start menu shortcut (.lnk) of a classic app, when one was found.</param>
/// <param name="Package">Package family name of a Store app.</param>
/// <param name="Removable">A Store app the user can uninstall (not a part of Windows).</param>
public sealed record LaunchpadCacheEntry(
    string Name,
    string Id,
    string? Icon = null,
    long IconStamp = 0,
    string? Target = null,
    string? Arguments = null,
    string? Link = null,
    string? Package = null,
    bool Removable = false)
{
    public LaunchpadApp App => new(Name, Id);
}

/// <summary>
/// The Launchpad catalog prepared by the helper process (<c>WacUI.exe --catalog</c>):
/// catalog.json plus one PNG per icon, in %LOCALAPPDATA%\WacUI\cache\launchpad.
/// </summary>
public sealed record LaunchpadCacheFile(int Version, int IconPixels, DateTime CreatedUtc, IReadOnlyList<LaunchpadCacheEntry> Apps)
{
    public const int CurrentVersion = 2; // 2: app details for the context menu
}

public static class LaunchpadCache
{
    public const string CatalogFileName = "catalog.json";

    /// <summary>Icon sizes the helper produces (pixels): the smallest one at least as large as needed is used.</summary>
    public static readonly IReadOnlyList<int> IconSizes = [32, 48, 64, 96, 128, 192, 256];

    /// <summary>Icons older than this are extracted again (apps change their icon when they update).</summary>
    public static readonly TimeSpan IconMaxAge = TimeSpan.FromDays(7);

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Pixel size for icons drawn at <paramref name="dip"/> on screens up to <paramref name="maxScale"/>.</summary>
    public static int IconPixelsFor(double dip, double maxScale)
    {
        var needed = (int)Math.Ceiling(dip * Math.Max(1.0, maxScale));
        return IconSizes.FirstOrDefault(s => s >= needed, IconSizes[^1]);
    }

    /// <summary>Stable file name for the icon of <paramref name="id"/> at <paramref name="pixels"/>.</summary>
    public static string IconFileName(string id, int pixels)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(id.ToUpperInvariant()));
        return $"{Convert.ToHexString(hash, 0, 10).ToLowerInvariant()}-{pixels}.png";
    }

    public static string Serialize(LaunchpadCacheFile file) => JsonSerializer.Serialize(file, Options);

    /// <summary>The catalog, or null when the text is not a valid catalog of the current version.</summary>
    public static LaunchpadCacheFile? TryDeserialize(string json)
    {
        try
        {
            var file = JsonSerializer.Deserialize<LaunchpadCacheFile>(json, Options);
            if (file is null || file.Version != LaunchpadCacheFile.CurrentVersion || file.Apps is null)
            {
                return null;
            }

            var apps = file.Apps
                .Where(a => a is not null && !string.IsNullOrWhiteSpace(a.Name) && !string.IsNullOrWhiteSpace(a.Id))
                .Select(a => a.Icon is { } icon && !IsPlainFileName(icon) ? a with { Icon = null } : a)
                .ToArray();
            return file with { Apps = apps };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Reads <see cref="CatalogFileName"/> in <paramref name="directory"/>; null when missing or invalid.</summary>
    public static LaunchpadCacheFile? TryRead(string directory)
    {
        try
        {
            var path = Path.Combine(directory, CatalogFileName);
            return File.Exists(path) ? TryDeserialize(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Writes the catalog atomically: readers see the old file or the new one, never half of it.</summary>
    public static void Write(string directory, LaunchpadCacheFile file)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, CatalogFileName);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, Serialize(file));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Files of the cache folder that the catalog no longer uses (removed apps, old sizes, leftovers).</summary>
    public static IReadOnlyList<string> UnusedFiles(IEnumerable<string> fileNames, LaunchpadCacheFile catalog)
    {
        var used = new HashSet<string>(catalog.Apps.Select(a => a.Icon).OfType<string>(), StringComparer.OrdinalIgnoreCase)
        {
            CatalogFileName,
        };
        return fileNames.Where(f => !used.Contains(f)).ToArray();
    }

    /// <summary>True when an icon extracted at <paramref name="stamp"/> (UTC ticks) must be extracted again.</summary>
    public static bool IsIconStale(long stamp, DateTime nowUtc) =>
        stamp <= 0 || nowUtc - new DateTime(stamp, DateTimeKind.Utc) > IconMaxAge;

    // Icon names come from the file: never let one point outside the cache folder.
    private static bool IsPlainFileName(string name) =>
        name.Length > 0 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name is not "." and not "..";
}
