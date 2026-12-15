using System.Collections.Concurrent;
using System.Diagnostics;

namespace WacUI.Core.Apps;

/// <summary>
/// Turns a foreground window into the name shown in the menu bar, e.g.
/// "Visual Studio Code" (file description), "Calculatrice" (Store app title).
/// </summary>
public sealed class AppNameResolver
{
    // Hosts whose real app name is only available as the window title.
    private static readonly HashSet<string> TitleHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "ApplicationFrameHost.exe",
    };

    private readonly Func<string, string?> _describe;
    private readonly ConcurrentDictionary<string, string> _cache = new(StringComparer.OrdinalIgnoreCase);

    public AppNameResolver()
        : this(DescribeFromVersionInfo)
    {
    }

    /// <param name="describe">Returns a human-readable name for an executable path, or null.</param>
    public AppNameResolver(Func<string, string?> describe)
    {
        _describe = describe;
    }

    public string Resolve(string? exePath, string? windowTitle)
    {
        var title = windowTitle?.Trim();

        if (string.IsNullOrWhiteSpace(exePath))
        {
            return string.IsNullOrEmpty(title) ? string.Empty : title;
        }

        var fileName = Path.GetFileName(exePath);
        if (TitleHosts.Contains(fileName) && !string.IsNullOrEmpty(title))
        {
            return title;
        }

        return _cache.GetOrAdd(exePath, path =>
        {
            var described = _describe(path)?.Trim();
            return string.IsNullOrEmpty(described) ? Path.GetFileNameWithoutExtension(path) : described;
        });
    }

    private static string? DescribeFromVersionInfo(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            return !string.IsNullOrWhiteSpace(info.FileDescription) ? info.FileDescription
                : !string.IsNullOrWhiteSpace(info.ProductName) ? info.ProductName
                : null;
        }
        catch (Exception ex) when (ex is FileNotFoundException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
