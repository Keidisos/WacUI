using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace WacUI.Core.TopBar;

public enum TopBarZone
{
    Left,
    Center,
    Right,
}

/// <summary>
/// Order of the top bar items in its three zones (%LOCALAPPDATA%\WacUI\topbar.json): built-in
/// items (<see cref="TopBarItems"/>) and notification-area icons pinned to the bar ("tray:…").
/// </summary>
public sealed class TopBarLayout
{
    public List<string> Left { get; set; } = [];

    public List<string> Center { get; set; } = [];

    public List<string> Right { get; set; } = [];

    public List<string> Zone(TopBarZone zone) => zone switch
    {
        TopBarZone.Left => Left,
        TopBarZone.Center => Center,
        _ => Right,
    };

    [JsonIgnore]
    public IEnumerable<string> All => Left.Concat(Center).Concat(Right);

    public TopBarLayout Clone() => new() { Left = [.. Left], Center = [.. Center], Right = [.. Right] };

    public bool SameAs(TopBarLayout other) =>
        Left.SequenceEqual(other.Left) && Center.SequenceEqual(other.Center) && Right.SequenceEqual(other.Right);
}

public static class TopBarItems
{
    public const string Menu = "menu";
    public const string AppName = "app-name";
    public const string Tray = "tray";
    public const string Bluetooth = "bluetooth";
    public const string Network = "network";
    public const string Sound = "sound";
    public const string Battery = "battery";
    public const string Clock = "clock";
    public const string Notifications = "notifications";
    public const string Power = "power";

    private const string TrayPinPrefix = "tray:";

    public static IReadOnlyList<string> BuiltIn { get; } =
        [Menu, AppName, Tray, Bluetooth, Network, Sound, Battery, Clock, Notifications, Power];

    /// <summary>The macOS arrangement: menu and app on the left, status items on the right.</summary>
    public static TopBarLayout Default() => new()
    {
        Left = [Menu, AppName],
        Right = [Tray, Bluetooth, Network, Sound, Battery, Clock, Notifications, Power],
    };

    public static bool IsTrayPin(string id) => id.StartsWith(TrayPinPrefix, StringComparison.Ordinal) && id.Length > TrayPinPrefix.Length;

    public static string TrayPin(string key) => TrayPinPrefix + key;

    /// <summary>
    /// Stable identity of a notification-area icon across restarts: its GUID when the app gives
    /// one, else its executable and icon id (the window handle changes on each run).
    /// </summary>
    public static string TrayKey(Guid? guid, string exeName, uint id) =>
        guid is { } g ? g.ToString("D") : $"{exeName.ToLowerInvariant()}/{id}";
}

public static class TopBarLayouts
{
    /// <summary>
    /// Every built-in item exactly once (one missing, e.g. added by a new version, goes back to
    /// its default zone), each pin once, unknown ids dropped.
    /// </summary>
    public static TopBarLayout Normalize(TopBarLayout? layout)
    {
        var result = new TopBarLayout();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var zone in Enum.GetValues<TopBarZone>())
        {
            foreach (var id in layout?.Zone(zone) ?? [])
            {
                if (id is not null && (TopBarItems.BuiltIn.Contains(id) || TopBarItems.IsTrayPin(id)) && seen.Add(id))
                {
                    result.Zone(zone).Add(id);
                }
            }
        }

        var defaults = TopBarItems.Default();
        foreach (var zone in Enum.GetValues<TopBarZone>())
        {
            var order = defaults.Zone(zone);
            foreach (var id in order.Where(seen.Add))
            {
                // After the default neighbour that precedes it, if any is in this zone.
                var target = result.Zone(zone);
                var before = order.Take(order.IndexOf(id)).Reverse().FirstOrDefault(target.Contains);
                target.Insert(before is null ? 0 : target.IndexOf(before) + 1, id);
            }
        }

        return result;
    }

    /// <summary>Moves (or adds) <paramref name="id"/> to <paramref name="index"/> in <paramref name="zone"/>.</summary>
    public static TopBarLayout Move(TopBarLayout layout, string id, TopBarZone zone, int index)
    {
        var result = layout.Clone();
        foreach (var z in Enum.GetValues<TopBarZone>())
        {
            result.Zone(z).Remove(id);
        }

        var target = result.Zone(zone);
        target.Insert(Math.Clamp(index, 0, target.Count), id);
        return Normalize(result);
    }

    /// <summary>Removes a pinned notification-area icon; built-in items cannot leave the bar.</summary>
    public static TopBarLayout Unpin(TopBarLayout layout, string id)
    {
        if (!TopBarItems.IsTrayPin(id))
        {
            return layout;
        }

        var result = layout.Clone();
        foreach (var zone in Enum.GetValues<TopBarZone>())
        {
            result.Zone(zone).Remove(id);
        }

        return result;
    }
}

/// <summary>Loads and saves %LOCALAPPDATA%\WacUI\topbar.json (atomic writes).</summary>
public sealed class TopBarLayoutStore(string path, ILogger<TopBarLayoutStore> logger)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public string FilePath => path;

    public TopBarLayout Load()
    {
        if (!File.Exists(path))
        {
            return TopBarItems.Default();
        }

        try
        {
            return TopBarLayouts.Normalize(JsonSerializer.Deserialize<TopBarLayout>(File.ReadAllText(path), Options));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Invalid {Path}: default top bar layout", path);
            return TopBarItems.Default();
        }
    }

    public void Save(TopBarLayout layout)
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
}
