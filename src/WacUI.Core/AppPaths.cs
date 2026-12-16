namespace WacUI.Core;

/// <summary>Per-user data locations, all under %LOCALAPPDATA%\WacUI.</summary>
public sealed class AppPaths
{
    public AppPaths(string localAppDataRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localAppDataRoot);
        Root = Path.Combine(localAppDataRoot, AppIdentity.AppName);
    }

    public static AppPaths ForCurrentUser() =>
        new(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    public string Root { get; }

    public string LogsDirectory => Path.Combine(Root, "logs");

    public string SettingsFile => Path.Combine(Root, "settings.json");

    /// <summary>Dock content (pinned apps).</summary>
    public string DockFile => Path.Combine(Root, "dock.json");

    public string TopBarFile => Path.Combine(Root, "topbar.json");

    /// <summary>Launchpad catalog and icons, written by the helper process (WacUI.exe --catalog).</summary>
    public string LaunchpadCacheDirectory => Path.Combine(Root, "cache", "launchpad");

    /// <summary>Serilog rolling-file pattern; the date is inserted before the extension.</summary>
    public string LogFilePattern => Path.Combine(LogsDirectory, "wacui-.log");

    public void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(LogsDirectory);
    }
}
