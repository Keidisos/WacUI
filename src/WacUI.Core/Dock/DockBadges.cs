using System.Globalization;
using System.Text.RegularExpressions;

namespace WacUI.Core.Dock;

/// <summary>State of a taskbar button's progress bar (TBPFLAG, ITaskbarList3::SetProgressState).</summary>
public enum TaskbarProgressState
{
    None = 0,
    Indeterminate = 1,
    Normal = 2,
    Error = 4,
    Paused = 8,
}

/// <summary>Progress shown under a Dock icon: a state and, unless indeterminate, a value from 0 to 1.</summary>
public readonly record struct TaskbarProgress(TaskbarProgressState State, double Value)
{
    public bool IsVisible => State != TaskbarProgressState.None;

    public bool IsIndeterminate => State == TaskbarProgressState.Indeterminate;

    /// <summary>The state from TBPFLAG flags (the strongest wins if several are set).</summary>
    public static TaskbarProgressState StateFromFlags(long flags) =>
        (flags & (int)TaskbarProgressState.Error) != 0 ? TaskbarProgressState.Error
        : (flags & (int)TaskbarProgressState.Paused) != 0 ? TaskbarProgressState.Paused
        : (flags & (int)TaskbarProgressState.Normal) != 0 ? TaskbarProgressState.Normal
        : (flags & (int)TaskbarProgressState.Indeterminate) != 0 ? TaskbarProgressState.Indeterminate
        : TaskbarProgressState.None;

    /// <summary>
    /// One progress for an app from its windows' (like the taskbar groups them): the most
    /// pressing state (error, paused, normal, then indeterminate) and the mean of the values.
    /// </summary>
    public static TaskbarProgress Combine(IEnumerable<TaskbarProgress> windows)
    {
        var shown = windows.Where(w => w.IsVisible).ToList();
        if (shown.Count == 0)
        {
            return default;
        }

        var state = shown.Select(w => w.State).OrderBy(Rank).First();
        var determinate = shown.Where(w => !w.IsIndeterminate).ToList();
        var value = determinate.Count == 0 ? 0 : determinate.Average(w => Math.Clamp(w.Value, 0, 1));
        return new TaskbarProgress(state, value);
    }

    private static int Rank(TaskbarProgressState state) => state switch
    {
        TaskbarProgressState.Error => 0,
        TaskbarProgressState.Paused => 1,
        TaskbarProgressState.Normal => 2,
        _ => 3,
    };
}

/// <summary>Matching notifications with Dock apps, and the badge text.</summary>
public static partial class NotificationBadges
{
    /// <summary>
    /// The app a notification comes from, from its AppUserModelID. Desktop apps without their
    /// own ID are known by their Start menu shortcut, whose ID is the executable's path, often
    /// relative to a known folder ("{1AC14E77-...}\WindowsPowerShell\v1.0\powershell.exe"):
    /// that one is matched by executable. Null if unknown.
    /// </summary>
    public static AppKey? KeyFor(string? appId, Func<Guid, string?> knownFolder)
    {
        if (string.IsNullOrWhiteSpace(appId))
        {
            return null;
        }

        var id = appId.Trim();
        var match = KnownFolderPath().Match(id);
        if (match.Success && Guid.TryParse(match.Groups["folder"].Value, out var folder))
        {
            return knownFolder(folder) is { Length: > 0 } root
                ? AppKey.For(null, Path.Combine(root, match.Groups["rest"].Value))
                : null;
        }

        if (Path.IsPathFullyQualified(id) && id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return AppKey.For(null, id);
        }

        return AppKey.For(id, null);
    }

    /// <summary>Notifications of <paramref name="app"/> among <paramref name="sources"/> (one entry per notification).</summary>
    public static int CountFor(AppKey app, IEnumerable<AppKey?> sources) =>
        sources.Count(source => source is { } key && Matches(app, key));

    /// <summary>The number in the badge: "1" to "99", then "99+"; empty for none.</summary>
    public static string Text(int count) =>
        count <= 0 ? string.Empty : count > 99 ? "99+" : count.ToString(CultureInfo.InvariantCulture);

    // A notification known by its executable matches an app with an ID by its executable too.
    private static bool Matches(AppKey app, AppKey source) =>
        source.AppUserModelId is null
            ? source.ExePath is not null && string.Equals(source.ExePath, app.ExePath, StringComparison.OrdinalIgnoreCase)
            : app.Matches(source);

    [GeneratedRegex(@"^\{(?<folder>[0-9A-Fa-f\-]{36})\}\\(?<rest>.+)$")]
    private static partial Regex KnownFolderPath();
}
