using System.Globalization;
using System.Text;

namespace WacUI.Core.Launchpad;

/// <summary>An application shown in the Launchpad.</summary>
/// <param name="Id">shell:AppsFolder id (AppUserModelID or path-like id).</param>
public sealed record LaunchpadApp(string Name, string Id);

/// <summary>Cleans the Start menu list for the Launchpad and searches it.</summary>
public static class LaunchpadCatalog
{
    // Documents, web links and folders that Start menu folders often contain next to apps.
    private static readonly HashSet<string> NonAppExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".chm", ".htm", ".html", ".url", ".txt", ".pdf", ".rtf", ".md", ".ini", ".log", ".xml",
    };

    private static readonly string[] UninstallPrefixes = ["uninstall", "desinstaller", "desinstallation"];

    private static readonly CompareInfo Compare = CultureInfo.GetCultureInfo("fr-FR").CompareInfo;

    /// <summary>Keeps real applications, without duplicates, sorted by name (French order).</summary>
    public static IReadOnlyList<LaunchpadApp> Clean(IEnumerable<LaunchpadApp> entries) =>
        entries
            .Where(IsApp)
            .DistinctBy(a => (Normalize(a.Name), a.Id.ToUpperInvariant()))
            .OrderBy(a => a.Name, Comparer<string>.Create((x, y) => Compare.Compare(x, y, CompareOptions.IgnoreCase)))
            .ToArray();

    public static bool IsApp(LaunchpadApp app)
    {
        var id = app.Id;
        if (id.Contains("://", StringComparison.Ordinal))
        {
            return false;
        }

        var normalized = Normalize(app.Name);
        if (UninstallPrefixes.Any(p => normalized.StartsWith(p, StringComparison.Ordinal)))
        {
            return false;
        }

        // Ids with a path: keep executables and the like; drop documents and folders.
        if (id.Contains('\\'))
        {
            var extension = Path.GetExtension(id);
            return extension.Length > 0 && !NonAppExtensions.Contains(extension);
        }

        return true;
    }

    /// <summary>
    /// Apps matching <paramref name="query"/> (case and accent insensitive): names starting
    /// with it first, then names with a word starting with it, then names containing it.
    /// An empty query returns every app.
    /// </summary>
    public static IReadOnlyList<LaunchpadApp> Search(IReadOnlyList<LaunchpadApp> apps, string? query)
    {
        var q = Normalize(query ?? string.Empty).Trim();
        if (q.Length == 0)
        {
            return apps;
        }

        return apps
            .Select(a => (App: a, Rank: Rank(Normalize(a.Name), q)))
            .Where(x => x.Rank >= 0)
            .OrderBy(x => x.Rank)
            .Select(x => x.App)
            .ToArray();
    }

    private static int Rank(string name, string query)
    {
        if (name.StartsWith(query, StringComparison.Ordinal))
        {
            return 0;
        }

        var index = name.IndexOf(query, StringComparison.Ordinal);
        if (index < 0)
        {
            return -1;
        }

        // A word starts with it ("note" finds "Bloc-notes").
        do
        {
            if (!char.IsLetterOrDigit(name[index - 1]))
            {
                return 1;
            }

            index = name.IndexOf(query, index + 1, StringComparison.Ordinal);
        }
        while (index > 0);

        return 2;
    }

    /// <summary>Lower case without accents: "Éditeur" → "editeur".</summary>
    public static string Normalize(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(char.ToLowerInvariant(c));
            }
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }
}
