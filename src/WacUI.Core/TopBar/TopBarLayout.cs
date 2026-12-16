using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace WacUI.Core.TopBar;

public enum TopBarZone
{
    Left,
    Center,
    Right,

    /// <summary>Items taken off the bar (shown again from Settings).</summary>
    Hidden,
}

/// <summary>
/// Order of the top bar items in its three zones (%LOCALAPPDATA%\WacUI\topbar.json): built-in
/// items (<see cref="TopBarItems"/>) and notification-area icons pinned to the bar ("tray:…").
/// Built-in items taken off the bar are kept in <see cref="Hidden"/>.
/// </summary>
public sealed class TopBarLayout
{
    /// <summary>Format of the file; older layouts are migrated by <see cref="TopBarLayouts.Normalize"/>.</summary>
    public int Version { get; set; }

    public List<string> Left { get; set; } = [];

    public List<string> Center { get; set; } = [];

    public List<string> Right { get; set; } = [];

    public List<string> Hidden { get; set; } = [];

    public List<string> Zone(TopBarZone zone) => zone switch
    {
        TopBarZone.Left => Left,
        TopBarZone.Center => Center,
        TopBarZone.Right => Right,
        _ => Hidden,
    };

    /// <summary>The items on the bar (not the hidden ones).</summary>
    [JsonIgnore]
    public IEnumerable<string> All => Left.Concat(Center).Concat(Right);

    public TopBarLayout Clone() => new() { Version = Version, Left = [.. Left], Center = [.. Center], Right = [.. Right], Hidden = [.. Hidden] };

    public bool SameAs(TopBarLayout other) =>
        Left.SequenceEqual(other.Left) && Center.SequenceEqual(other.Center) && Right.SequenceEqual(other.Right) && Hidden.SequenceEqual(other.Hidden);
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
    public const string ControlCenter = "control-center";

    private const string TrayPinPrefix = "tray:";

    public static IReadOnlyList<string> BuiltIn { get; } =
        [Menu, AppName, Tray, Bluetooth, Network, Sound, Battery, Clock, Notifications, Power, ControlCenter];

    /// <summary>Current <see cref="TopBarLayout.Version"/>.</summary>
    public const int LayoutVersion = 2;

    /// <summary>
    /// The macOS arrangement: menu and app on the left, status items on the right, Bluetooth,
    /// network and sound in the control centre (their own icons hidden).
    /// </summary>
    public static TopBarLayout Default() => new()
    {
        Version = LayoutVersion,
        Left = [Menu, AppName],
        Right = [Tray, Battery, ControlCenter, Clock, Notifications, Power],
        Hidden = [Bluetooth, Network, Sound],
    };

    /// <summary>Every built-in item but the WacUI menu (the way to Settings, where hidden items come back).</summary>
    public static bool IsHideable(string id) => id != Menu && BuiltIn.Contains(id);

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
    /// its default zone), each pin once and on the bar, the WacUI menu never hidden, unknown ids
    /// dropped. A layout saved by an older version is migrated first.
    /// </summary>
    public static TopBarLayout Normalize(TopBarLayout? layout)
    {
        layout = Migrate(layout);
        var result = new TopBarLayout { Version = TopBarItems.LayoutVersion };
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var zone in Enum.GetValues<TopBarZone>())
        {
            foreach (var id in layout?.Zone(zone) ?? [])
            {
                if (id is not null && IsAllowed(id, zone) && seen.Add(id))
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

    /// <summary>Takes an item off the bar: a pin goes back to the chevron list, the WacUI menu stays.</summary>
    public static TopBarLayout Hide(TopBarLayout layout, string id)
    {
        if (TopBarItems.IsTrayPin(id))
        {
            return Unpin(layout, id);
        }

        return TopBarItems.IsHideable(id) ? Move(layout, id, TopBarZone.Hidden, int.MaxValue) : layout;
    }

    /// <summary>Puts a hidden item back on the right, before the control centre (or the clock).</summary>
    public static TopBarLayout Show(TopBarLayout layout, string id)
    {
        if (!layout.Hidden.Contains(id))
        {
            return layout;
        }

        var right = layout.Right;
        var index = right.IndexOf(TopBarItems.ControlCenter);
        if (index < 0)
        {
            index = right.IndexOf(TopBarItems.Clock);
        }

        return Move(layout, id, TopBarZone.Right, index < 0 ? right.Count : index);
    }

    private static bool IsAllowed(string id, TopBarZone zone) => zone == TopBarZone.Hidden
        ? TopBarItems.IsHideable(id)
        : TopBarItems.BuiltIn.Contains(id) || TopBarItems.IsTrayPin(id);

    private static TopBarLayout? Migrate(TopBarLayout? layout)
    {
        if (layout is null || layout.Version >= TopBarItems.LayoutVersion)
        {
            return layout;
        }

        var result = layout.Clone();
        if (layout.Version < 2)
        {
            // Version 2: the control centre takes the place of the Bluetooth, network and sound icons.
            foreach (var id in new[] { TopBarItems.Bluetooth, TopBarItems.Network, TopBarItems.Sound })
            {
                foreach (var zone in Enum.GetValues<TopBarZone>())
                {
                    result.Zone(zone).Remove(id);
                }

                result.Hidden.Add(id);
            }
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
