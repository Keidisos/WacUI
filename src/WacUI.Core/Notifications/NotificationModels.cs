using System.Globalization;

namespace WacUI.Core.Notifications;

/// <summary>A notification of the Windows notification center (a toast an app sent).</summary>
/// <param name="AppId">AppUserModelID of the app, to show its icon and open it; null if Windows does not give it.</param>
public sealed record NotificationItem(uint Id, string AppName, string? AppId, string Title, string Body, DateTimeOffset Created);

/// <summary>The notifications of one app, newest first.</summary>
public sealed record NotificationGroup(string AppName, string? AppId, IReadOnlyList<NotificationItem> Items);

/// <summary>Whether Windows lets WacUI read the notifications (Settings > Privacy > Notifications).</summary>
public enum NotificationAccess
{
    Unknown,
    Allowed,
    Denied,
    Unavailable,
}

public static class NotificationText
{
    /// <summary>The first non-blank text is the title, the following ones the body (one per line).</summary>
    public static (string Title, string Body) Split(IEnumerable<string?> texts)
    {
        var lines = texts.Select(t => t?.Trim()).Where(t => !string.IsNullOrEmpty(t)).Cast<string>().ToList();
        return lines.Count == 0
            ? (string.Empty, string.Empty)
            : (lines[0], string.Join(Environment.NewLine, lines.Skip(1)));
    }

    /// <summary>
    /// Groups by app (AppUserModelID, else name), the app with the latest notification first,
    /// each group newest first, like the Windows notification center.
    /// </summary>
    public static IReadOnlyList<NotificationGroup> Group(IEnumerable<NotificationItem> items) =>
        items
            .GroupBy(i => i.AppId ?? i.AppName, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var sorted = g.OrderByDescending(i => i.Created).ThenByDescending(i => i.Id).ToList();
                return new NotificationGroup(sorted[0].AppName, sorted[0].AppId, sorted);
            })
            .OrderByDescending(g => g.Items[0].Created)
            .ToList();

    /// <summary>Notifications that arrived after the panel was last opened.</summary>
    public static bool HasUnseen(IEnumerable<NotificationItem> items, DateTimeOffset lastSeen) =>
        items.Any(i => i.Created > lastSeen);

    /// <summary>
    /// "À l'instant", "Il y a 5 min", the time the same day, "Hier", the weekday within a week,
    /// else the date.
    /// </summary>
    public static string RelativeTime(DateTimeOffset created, DateTimeOffset now, CultureInfo culture)
    {
        var elapsed = now - created;
        if (elapsed < TimeSpan.FromMinutes(1))
        {
            return "À l'instant";
        }

        if (elapsed < TimeSpan.FromHours(1))
        {
            return $"Il y a {(int)elapsed.TotalMinutes} min";
        }

        var local = created.ToOffset(now.Offset);
        var days = (now.Date - local.Date).Days;
        if (days == 0)
        {
            return local.ToString("t", culture);
        }

        if (days == 1)
        {
            return "Hier";
        }

        if (days < 7)
        {
            var day = local.ToString("dddd", culture);
            return char.ToUpper(day[0], culture) + day[1..];
        }

        return local.ToString("d MMM", culture);
    }
}
