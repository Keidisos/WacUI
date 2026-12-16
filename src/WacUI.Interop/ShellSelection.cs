using Windows.Win32;
using Windows.Win32.UI.Shell.Common;

namespace WacUI.Interop;

/// <summary>
/// Shell items acted on together (a context menu, a drag): files given by their paths, or
/// items that have none (Recycle Bin items) given by their ID lists (<see cref="ShellIds"/>).
/// </summary>
public sealed unsafe class ShellSelection
{
    private readonly IReadOnlyList<string>? _paths;
    private readonly IReadOnlyList<byte[]>? _ids;

    private ShellSelection(IReadOnlyList<string>? paths, IReadOnlyList<byte[]>? ids)
    {
        _paths = paths;
        _ids = ids;
    }

    public static ShellSelection FromPaths(IReadOnlyList<string> paths) => new(paths, null);

    /// <param name="ids">Absolute ID lists, as <see cref="ShellIds.Of"/> gives them.</param>
    public static ShellSelection FromIds(IReadOnlyList<byte[]> ids) => new(null, ids);

    public int Count => _paths?.Count ?? _ids!.Count;

    /// <summary>The items' absolute ID lists, to free with <see cref="Free"/>; null if one cannot be had.</summary>
    internal ITEMIDLIST*[]? Allocate()
    {
        if (Count == 0)
        {
            return null;
        }

        var pidls = new ITEMIDLIST*[Count];
        for (var i = 0; i < pidls.Length; i++)
        {
            pidls[i] = _paths is not null ? Parse(_paths[i]) : ShellIds.ToPidl(_ids![i]);
            if (pidls[i] == null)
            {
                Free(pidls);
                return null;
            }
        }

        return pidls;
    }

    internal static void Free(ITEMIDLIST*[] pidls)
    {
        foreach (var pidl in pidls)
        {
            if (pidl != null)
            {
                PInvoke.CoTaskMemFree(pidl);
            }
        }
    }

    private static ITEMIDLIST* Parse(string path) =>
        PInvoke.SHParseDisplayName(path, null, out var pidl, 0, out _).Succeeded ? pidl : null;
}

/// <summary>Shell item ID lists (PIDLs) kept as bytes, to name items that have no path.</summary>
public static unsafe class ShellIds
{
    /// <summary>A copy of an absolute ID list.</summary>
    internal static byte[] Of(ITEMIDLIST* pidl)
    {
        var size = (int)PInvoke.ILGetSize(pidl);
        var bytes = new byte[size];
        new ReadOnlySpan<byte>(pidl, size).CopyTo(bytes);
        return bytes;
    }

    /// <summary>An ID list allocated with CoTaskMemAlloc from its bytes.</summary>
    internal static ITEMIDLIST* ToPidl(byte[] bytes)
    {
        if (bytes.Length < 2)
        {
            return null;
        }

        var pidl = (ITEMIDLIST*)System.Runtime.InteropServices.Marshal.AllocCoTaskMem(bytes.Length);
        bytes.CopyTo(new Span<byte>(pidl, bytes.Length));
        return pidl;
    }
}
