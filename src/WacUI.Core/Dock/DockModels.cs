using WacUI.Interop;

namespace WacUI.Core.Dock;

/// <summary>An application kept in the Dock (persisted in dock.json).</summary>
/// <param name="Name">Label shown in the tooltip.</param>
/// <param name="LaunchPath">What to open: a .lnk, an .exe or "shell:AppsFolder\{AUMID}".</param>
/// <param name="Arguments">Arguments when <paramref name="LaunchPath"/> is an executable.</param>
/// <param name="TargetPath">Executable behind the pin, used to recognise its windows.</param>
/// <param name="AppUserModelId">AppUserModelID behind the pin, used to recognise its windows.</param>
public sealed record PinnedApp(
    string Name,
    string LaunchPath,
    string? Arguments = null,
    string? TargetPath = null,
    string? AppUserModelId = null)
{
    public AppKey Key => AppKey.For(AppUserModelId, TargetPath);
}

/// <summary>dock.json content.</summary>
public sealed class DockLayout
{
    public int Version { get; set; } = 1;

    /// <summary>The Windows taskbar pins were imported once (never again, even if the Dock is emptied).</summary>
    public bool TaskbarImported { get; set; }

    public List<PinnedApp> Pinned { get; set; } = [];

    /// <summary>
    /// Folders right of the separator. Null in a dock.json from before stacks: the Downloads
    /// stack is added once, and an emptied list stays empty.
    /// </summary>
    public List<DockStack>? Stacks { get; set; }

    /// <summary>How the Recycle Bin opens (sort, view); null for the defaults.</summary>
    public DockStack? Trash { get; set; }
}

/// <summary>
/// Identity used to match windows with pins: the AppUserModelID when known, otherwise the
/// executable path. Case-insensitive, like Windows paths and AUMIDs.
/// </summary>
public readonly record struct AppKey(string? AppUserModelId, string? ExePath)
{
    private const string ExplorerAumid = "Microsoft.Windows.Explorer";

    private static readonly string ExplorerPath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    public static AppKey For(string? aumid, string? exePath)
    {
        var path = string.IsNullOrWhiteSpace(exePath) ? null : Normalize(exePath);
        var id = string.IsNullOrWhiteSpace(aumid) ? null : aumid.Trim();

        // File Explorer windows carry no AUMID, while its pin carries only one.
        if (id is null && path is not null && string.Equals(path, Normalize(ExplorerPath), StringComparison.OrdinalIgnoreCase))
        {
            id = ExplorerAumid;
        }

        return new AppKey(id, path);
    }

    public static AppKey For(TopLevelWindow window) => For(window.AppUserModelId, window.ProcessPath);

    /// <summary>Same application: same AUMID if both have one, otherwise same executable.</summary>
    public bool Matches(AppKey other)
    {
        if (AppUserModelId is not null && other.AppUserModelId is not null)
        {
            return string.Equals(AppUserModelId, other.AppUserModelId, StringComparison.OrdinalIgnoreCase);
        }

        return ExePath is not null && other.ExePath is not null
            && string.Equals(ExePath, other.ExePath, StringComparison.OrdinalIgnoreCase);
    }

    public bool IsEmpty => AppUserModelId is null && ExePath is null;

    public override string ToString() => AppUserModelId ?? ExePath ?? "(unknown)";

    private static string Normalize(string path)
    {
        try
        {
            return Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.Trim().Trim('"')));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }
}

/// <summary>Windows of one application, topmost (most recently used) first.</summary>
public sealed record RunningApp(AppKey Key, IReadOnlyList<TopLevelWindow> Windows)
{
    public TopLevelWindow Main => Windows[0];
}

/// <summary>One application slot of the Dock: pinned, running, or both.</summary>
public sealed record DockApp(AppKey Key, PinnedApp? Pin, RunningApp? Running)
{
    public bool IsPinned => Pin is not null;

    public bool IsRunning => Running is { Windows.Count: > 0 };
}

public enum DockClickKind
{
    Launch,
    Activate,
    Minimize,
}

public readonly record struct DockClickAction(DockClickKind Kind, nint Window = 0);
