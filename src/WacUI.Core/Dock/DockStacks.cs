using System.Text.Json.Serialization;

namespace WacUI.Core.Dock;

/// <summary>Order of a stack's contents.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<StackSort>))]
public enum StackSort
{
    /// <summary>Newest first, by creation time: when a file arrived in the folder (a download, a copy).</summary>
    DateAdded,
    DateModified,
    Name,
    /// <summary>Folders first, then by extension, then by name.</summary>
    Kind,
}

/// <summary>How a stack looks in the Dock.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<StackDisplay>))]
public enum StackDisplay
{
    /// <summary>The first items of the folder, piled up.</summary>
    Stack,
    /// <summary>The folder's own icon.</summary>
    Folder,
}

/// <summary>How a stack opens.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<StackView>))]
public enum StackView
{
    /// <summary>A fan when the items fit in one, otherwise a grid.</summary>
    Automatic,
    Fan,
    Grid,
    List,
}

/// <summary>A folder kept in the Dock, right of the separator (dock.json).</summary>
public sealed record DockStack(
    string Path,
    StackSort Sort = StackSort.DateAdded,
    StackDisplay Display = StackDisplay.Stack,
    StackView View = StackView.Automatic);

/// <summary>A file or folder shown in a stack.</summary>
public sealed record StackEntry(string Path, string Name, bool IsFolder, DateTime CreatedUtc, DateTime ModifiedUtc)
{
    /// <summary>
    /// The item's shell ID list, for items reached through the shell rather than by path:
    /// Recycle Bin items, whose Path is the file the bin keeps and CreatedUtc the date deleted.
    /// </summary>
    public byte[]? ShellId { get; init; }

    public string Extension => IsFolder ? string.Empty : System.IO.Path.GetExtension(Name);
}

/// <summary>The sorted contents of a stack's folder: the first entries and how many there are in all.</summary>
public sealed record StackContents(bool FolderExists, IReadOnlyList<StackEntry> Entries, int Total)
{
    public static readonly StackContents Missing = new(false, [], 0);

    public int Hidden => Total - Entries.Count;
}

/// <summary>Reading, sorting and laying out stacks.</summary>
public static class DockStacks
{
    /// <summary>Most items a fan shows; more and Automatic opens a grid.</summary>
    public const int FanCapacity = 10;

    /// <summary>Most items a grid or list shows: the rest is one click away in File Explorer.</summary>
    public const int MaxEntries = 120;

    /// <summary>Items drawn on a stack's Dock icon.</summary>
    public const int IconLayers = 3;

    /// <summary>Downloads in progress: the stack does not announce these, only the finished file.</summary>
    private static readonly HashSet<string> PartialExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".crdownload", ".part", ".partial", ".download", ".tmp", ".opdownload",
    };

    /// <summary>The stack of a new Dock: the Downloads folder, as on macOS.</summary>
    public static IReadOnlyList<DockStack> Defaults(string? downloadsFolder) =>
        string.IsNullOrWhiteSpace(downloadsFolder) ? [] : [new DockStack(downloadsFolder)];

    /// <summary>The view a stack opens with, for <paramref name="count"/> items.</summary>
    public static StackView ViewFor(StackView chosen, int count) =>
        chosen == StackView.Automatic ? (count <= FanCapacity ? StackView.Fan : StackView.Grid) : chosen;

    public static IReadOnlyList<StackEntry> Sort(IEnumerable<StackEntry> entries, StackSort sort)
    {
        var names = StringComparer.Create(System.Globalization.CultureInfo.CurrentCulture, ignoreCase: true);
        return sort switch
        {
            StackSort.DateModified => entries.OrderByDescending(e => e.ModifiedUtc).ThenBy(e => e.Name, names).ToList(),
            StackSort.Name => entries.OrderBy(e => e.Name, NaturalComparer.Instance).ToList(),
            StackSort.Kind => entries
                .OrderByDescending(e => e.IsFolder)
                .ThenBy(e => e.Extension, StringComparer.OrdinalIgnoreCase)
                .ThenBy(e => e.Name, NaturalComparer.Instance)
                .ToList(),
            _ => entries.OrderByDescending(e => e.CreatedUtc).ThenBy(e => e.Name, names).ToList(),
        };
    }

    /// <summary>
    /// The visible files and folders of <paramref name="folder"/> (hidden and system items
    /// left out, like File Explorer by default), sorted, at most <paramref name="max"/>.
    /// </summary>
    public static StackContents Read(string folder, StackSort sort, int max = MaxEntries)
    {
        var directory = new DirectoryInfo(folder);
        if (!directory.Exists)
        {
            return StackContents.Missing;
        }

        var entries = new List<StackEntry>();
        try
        {
            var options = new EnumerationOptions
            {
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
            };
            foreach (var info in directory.EnumerateFileSystemInfos("*", options))
            {
                entries.Add(new StackEntry(
                    info.FullName,
                    info.Name,
                    info is DirectoryInfo,
                    info.CreationTimeUtc,
                    info.LastWriteTimeUtc));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Unreadable now (removed while listing, no access): show what was read.
        }

        var sorted = Sort(entries, sort);
        return new StackContents(true, sorted.Take(Math.Max(0, max)).ToList(), sorted.Count);
    }

    /// <summary>
    /// Whether a file that just appeared in a stack's folder is worth a bounce: a finished
    /// download or a file put there, not a download still in progress nor a hidden file.
    /// </summary>
    public static bool IsArrival(string name, FileAttributes attributes) =>
        !string.IsNullOrWhiteSpace(name)
        && (attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.Temporary)) == 0
        && !PartialExtensions.Contains(System.IO.Path.GetExtension(name))
        && !name.StartsWith("~$", StringComparison.Ordinal)
        && !name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether dropping <paramref name="source"/> into <paramref name="folder"/> moves it (same
    /// volume) or copies it (another volume), as File Explorer does; Ctrl forces a copy and
    /// Shift a move.
    /// </summary>
    public static bool DropMoves(string source, string folder, bool ctrl, bool shift)
    {
        if (ctrl)
        {
            return false;
        }

        if (shift)
        {
            return true;
        }

        return string.Equals(System.IO.Path.GetPathRoot(source), System.IO.Path.GetPathRoot(folder), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Places of a fan's items, closest to the Dock first: each row rises by
    /// <paramref name="step"/> and the column bends to the right, rows tilting with it, along a
    /// circle of radius <paramref name="radius"/> centred left of the stack, as on macOS.
    /// X and Y are offsets of the row's icon centre from the stack icon's top centre (Y up is
    /// negative); Angle is in degrees, clockwise.
    /// </summary>
    public static IReadOnlyList<FanSlot> Fan(int count, double step, double gap, double radius = 1500)
    {
        var slots = new List<FanSlot>(Math.Max(0, count));
        for (var i = 0; i < count; i++)
        {
            var rise = gap + (step / 2) + (i * step);
            var clamped = Math.Min(rise, radius * 0.95);
            var x = radius - Math.Sqrt((radius * radius) - (clamped * clamped));
            var angle = Math.Asin(clamped / radius) * 180 / Math.PI;
            slots.Add(new FanSlot(x, -rise, angle));
        }

        return slots;
    }
}

/// <summary>Place of a fan row (see <see cref="DockStacks.Fan"/>).</summary>
public readonly record struct FanSlot(double X, double Y, double Angle);

/// <summary>Names compared the way File Explorer lists them: "2" before "10", case ignored.</summary>
public sealed class NaturalComparer : IComparer<string>
{
    public static readonly NaturalComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }

        if (x is null)
        {
            return -1;
        }

        if (y is null)
        {
            return 1;
        }

        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsDigit(x[i]) && char.IsDigit(y[j]))
            {
                var startI = i;
                var startJ = j;
                while (i < x.Length && char.IsDigit(x[i]))
                {
                    i++;
                }

                while (j < y.Length && char.IsDigit(y[j]))
                {
                    j++;
                }

                var a = x[startI..i].TrimStart('0');
                var b = y[startJ..j].TrimStart('0');
                var byLength = a.Length.CompareTo(b.Length);
                if (byLength != 0)
                {
                    return byLength;
                }

                var byDigits = string.CompareOrdinal(a, b);
                if (byDigits != 0)
                {
                    return byDigits;
                }

                continue;
            }

            var byChar = string.Compare(x, i, y, j, 1, System.Globalization.CultureInfo.CurrentCulture, System.Globalization.CompareOptions.IgnoreCase);
            if (byChar != 0)
            {
                return byChar;
            }

            i++;
            j++;
        }

        return (x.Length - i).CompareTo(y.Length - j);
    }
}
