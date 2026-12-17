using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.System.Com;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.Shell.Common;

namespace WacUI.Interop;

/// <summary>
/// BGRA pixels (top-down rows) with straight, not premultiplied, alpha: the shell's DIBs are
/// not premultiplied, and reading them as Pbgra32 draws a light fringe around every icon.
/// </summary>
public sealed record ShellImage(int Width, int Height, byte[] Pixels);

/// <summary>Resolved shortcut (.lnk) contents.</summary>
public sealed record ShellLinkInfo(string? TargetPath, string? Arguments, string? WorkingDirectory, string? AppUserModelId);

/// <summary>
/// Shell items: high-resolution icons (IShellItemImageFactory), display names and shortcuts.
/// Accepts file paths and shell parsing names such as "shell:AppsFolder\{AUMID}" or
/// "::{645FF040-5081-101B-9F08-00AA002F954E}" (Recycle Bin).
/// Call from an STA thread: some shell extensions require it.
/// </summary>
public static unsafe class ShellItems
{
    public const string RecycleBin = "::{645FF040-5081-101B-9F08-00AA002F954E}";

    private const uint SlgpRawPath = 0x4; // SLGP_RAWPATH: keep environment variables, expanded below

    /// <summary>Path of a known folder (FOLDERID_*), or null if there is none on this PC.</summary>
    public static string? KnownFolderPath(Guid id)
    {
        var result = PInvoke.SHGetKnownFolderPath(in id, KNOWN_FOLDER_FLAG.KF_FLAG_DEFAULT, null, out var path);
        using (path)
        {
            return result.Succeeded && !path.IsInvalid ? Marshal.PtrToStringUni(path.DangerousGetHandle()) : null;
        }
    }

    /// <param name="thumbnail">A document's thumbnail (picture, PDF page…) when it has one, else its icon.</param>
    public static ShellImage? TryGetImage(string parsingName, int sizePx, bool thumbnail = false)
    {
        IShellItemImageFactory? factory = null;
        HBITMAP bitmap = default;
        try
        {
            factory = CreateItem(parsingName, typeof(IShellItemImageFactory).GUID) as IShellItemImageFactory;
            if (factory is null)
            {
                return null;
            }

            // As large as asked (no blurry upscaled 32 px icons); icon only unless a thumbnail is wanted.
            var flags = thumbnail ? SIIGBF.SIIGBF_BIGGERSIZEOK : SIIGBF.SIIGBF_BIGGERSIZEOK | SIIGBF.SIIGBF_ICONONLY;
            factory.GetImage(new SIZE(sizePx, sizePx), flags, &bitmap);
            return bitmap.IsNull ? null : ReadPixels(bitmap);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException)
        {
            return null;
        }
        finally
        {
            if (!bitmap.IsNull)
            {
                PInvoke.DeleteObject(bitmap);
            }

            if (factory is not null)
            {
                Marshal.ReleaseComObject(factory);
            }
        }
    }

    /// <summary>Name shown by Explorer (e.g. a Store app's name for shell:AppsFolder\AUMID).</summary>
    public static string? TryGetDisplayName(string parsingName)
    {
        IShellItem? item = null;
        try
        {
            item = CreateItem(parsingName, typeof(IShellItem).GUID) as IShellItem;
            if (item is null)
            {
                return null;
            }

            item.GetDisplayName(SIGDN.SIGDN_NORMALDISPLAY, out var name);
            try
            {
                return name.ToString();
            }
            finally
            {
                PInvoke.CoTaskMemFree(name.Value);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException)
        {
            return null;
        }
        finally
        {
            if (item is not null)
            {
                Marshal.ReleaseComObject(item);
            }
        }
    }

    /// <summary>Reads a .lnk file (target, arguments, working directory, AppUserModelID).</summary>
    public static ShellLinkInfo? TryReadLink(string lnkPath)
    {
        object? link = null;
        try
        {
            link = new ShellLink();
            fixed (char* path = lnkPath)
            {
                ((IPersistFile)link).Load(new PCWSTR(path), STGM.STGM_READ);
            }

            var shellLink = (IShellLinkW)link;

            const int Max = 2048;
            var buffer = stackalloc char[Max];

            string? target = null;
            try
            {
                buffer[0] = '\0';
                shellLink.GetPath(new PWSTR(buffer), Max, null, SlgpRawPath);
                target = Environment.ExpandEnvironmentVariables(new string(buffer));
            }
            catch (COMException)
            {
            }

            buffer[0] = '\0';
            shellLink.GetArguments(new PWSTR(buffer), Max);
            var arguments = new string(buffer);
            buffer[0] = '\0';
            shellLink.GetWorkingDirectory(new PWSTR(buffer), Max);
            var workingDirectory = new string(buffer);

            string? aumid = null;
            if (link is Windows.Win32.UI.Shell.PropertiesSystem.IPropertyStore store)
            {
                var key = PInvoke.PKEY_AppUserModel_ID;
                store.GetValue(&key, out var value);
                try
                {
                    aumid = PropVariants.ToStringOrNull(ref value);
                }
                finally
                {
                    PInvoke.PropVariantClear(ref value);
                }
            }

            return new ShellLinkInfo(
                NullIfEmpty(target),
                NullIfEmpty(arguments),
                NullIfEmpty(Environment.ExpandEnvironmentVariables(workingDirectory)),
                aumid);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or FileNotFoundException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            if (link is not null)
            {
                Marshal.ReleaseComObject(link);
            }
        }
    }

    /// <summary>Parsing-name prefix that launches (and draws) an entry of <see cref="EnumerateApps"/>.</summary>
    public const string AppsFolderPrefix = @"shell:AppsFolder\";

    /// <summary>
    /// The applications of shell:AppsFolder, i.e. the Start menu's "All apps": classic apps
    /// from both Start menu folders and Store/packaged apps. Id is the AppUserModelID or the
    /// path-like id the shell gives; launch with <see cref="AppsFolderPrefix"/> + Id.
    /// Call from an STA thread.
    /// </summary>
    public static IReadOnlyList<ShellAppEntry> EnumerateApps()
    {
        var result = new List<ShellAppEntry>();
        IShellItem? folder = null;
        IEnumShellItems? items = null;
        try
        {
            folder = CreateItem("shell:AppsFolder", typeof(IShellItem).GUID) as IShellItem;
            if (folder is null)
            {
                return result;
            }

            folder.BindToHandler(null!, PInvoke.BHID_EnumItems, out items);
            var buffer = new IShellItem[1];
            while (true)
            {
                items.Next(buffer, out var fetched);
                if (fetched == 0 || buffer[0] is not { } item)
                {
                    break;
                }

                try
                {
                    var name = GetName(item, SIGDN.SIGDN_NORMALDISPLAY);
                    var id = GetName(item, SIGDN.SIGDN_PARENTRELATIVEPARSING);
                    if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(id))
                    {
                        result.Add(new ShellAppEntry(name, id, GetString(item, PInvoke.PKEY_Link_TargetParsingPath), GetString(item, PInvoke.PKEY_Link_Arguments)));
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(item);
                    buffer[0] = null!;
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException)
        {
            // Return what was read so far.
        }
        finally
        {
            if (items is not null)
            {
                Marshal.ReleaseComObject(items);
            }

            if (folder is not null)
            {
                Marshal.ReleaseComObject(folder);
            }
        }

        return result;
    }

    /// <summary>
    /// The items of the Recycle Bin (all drives), as File Explorer lists them: original name,
    /// date deleted, the file kept in $Recycle.Bin (for thumbnails) and the item's ID list (for
    /// its menu, a restore). Call from an STA thread.
    /// </summary>
    public static IReadOnlyList<RecycledItem> EnumerateRecycleBin()
    {
        var result = new List<RecycledItem>();
        IShellItem? bin = null;
        IEnumShellItems? items = null;
        // System.Recycle.DateDeleted (propkey.h).
        var dateDeleted = new PROPERTYKEY { fmtid = new Guid("9B174B33-40FF-11D2-A27E-00C04FC30871"), pid = 3 };
        try
        {
            bin = CreateItem(RecycleBin, typeof(IShellItem).GUID) as IShellItem;
            if (bin is null)
            {
                return result;
            }

            bin.BindToHandler(null!, PInvoke.BHID_EnumItems, out items);
            var buffer = new IShellItem[1];
            while (true)
            {
                items.Next(buffer, out var fetched);
                if (fetched == 0 || buffer[0] is not { } item)
                {
                    break;
                }

                ITEMIDLIST* pidl = null;
                try
                {
                    var name = GetName(item, SIGDN.SIGDN_NORMALDISPLAY);
                    string? file = null;
                    try
                    {
                        file = GetName(item, SIGDN.SIGDN_FILESYSPATH);
                    }
                    catch (COMException)
                    {
                    }

                    if (string.IsNullOrEmpty(name) || PInvoke.SHGetIDListFromObject(item, out pidl).Failed || pidl == null)
                    {
                        continue;
                    }

                    var isFolder = file is not null && Directory.Exists(file);
                    // The bin names its items by their original path: keep the name only.
                    if (Path.IsPathRooted(name) && Path.GetFileName(name.TrimEnd('\\')) is { Length: > 0 } leaf)
                    {
                        name = leaf;
                    }

                    // The display name follows "hide extensions"; the kept file has the real one.
                    if (!isFolder && Path.GetExtension(file) is { Length: > 1 } extension
                        && !name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                    {
                        name += extension;
                    }

                    var modified = file is null ? DateTime.MinValue : isFolder ? Directory.GetLastWriteTimeUtc(file) : File.GetLastWriteTimeUtc(file);
                    var deleted = GetDate(item, dateDeleted) ?? modified;
                    result.Add(new RecycledItem(name, file, isFolder, deleted, modified, ShellIds.Of(pidl)));
                }
                catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException or ArgumentException)
                {
                    // Skip the item.
                }
                finally
                {
                    if (pidl != null)
                    {
                        PInvoke.CoTaskMemFree(pidl);
                    }

                    Marshal.ReleaseComObject(item);
                    buffer[0] = null!;
                }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException)
        {
            // Return what was read so far.
        }
        finally
        {
            if (items is not null)
            {
                Marshal.ReleaseComObject(items);
            }

            if (bin is not null)
            {
                Marshal.ReleaseComObject(bin);
            }
        }

        return result;
    }

    /// <summary>A date property of a shell item (UTC), or null when it has none.</summary>
    private static DateTime? GetDate(IShellItem item, PROPERTYKEY key)
    {
        if (item is not IShellItem2 item2)
        {
            return null;
        }

        try
        {
            System.Runtime.InteropServices.ComTypes.FILETIME time;
            item2.GetFileTime(&key, &time);
            var ticks = ((long)time.dwHighDateTime << 32) | (uint)time.dwLowDateTime;
            return ticks > 0 ? DateTime.FromFileTimeUtc(ticks) : null;
        }
        catch (COMException)
        {
            return null;
        }
    }

    private static string? GetName(IShellItem item, SIGDN kind)
    {
        item.GetDisplayName(kind, out var name);
        try
        {
            return name.ToString();
        }
        finally
        {
            PInvoke.CoTaskMemFree(name.Value);
        }
    }

    /// <summary>A string property of a shell item, or null when it has none.</summary>
    private static string? GetString(IShellItem item, PROPERTYKEY key)
    {
        if (item is not IShellItem2 item2)
        {
            return null;
        }

        try
        {
            PWSTR value;
            item2.GetString(&key, &value);
            try
            {
                return NullIfEmpty(value.ToString());
            }
            finally
            {
                PInvoke.CoTaskMemFree(value.Value);
            }
        }
        catch (COMException)
        {
            return null; // property not set
        }
    }

    /// <summary>
    /// Opens the folder of <paramref name="path"/> in File Explorer with the file selected
    /// (SHOpenFolderAndSelectItems): an Explorer window already showing it is reused.
    /// </summary>
    public static bool SelectInExplorer(string path)
    {
        ITEMIDLIST* pidl = null;
        try
        {
            if (PInvoke.SHParseDisplayName(path, null, out pidl, 0, out _).Failed || pidl == null)
            {
                return false;
            }

            return PInvoke.SHOpenFolderAndSelectItems(in *pidl, 0, null, 0).Succeeded;
        }
        finally
        {
            if (pidl != null)
            {
                PInvoke.CoTaskMemFree(pidl);
            }
        }
    }

    /// <summary>
    /// Opens <paramref name="folder"/> in File Explorer with <paramref name="paths"/> (items of
    /// that folder) selected, reusing a window already showing it.
    /// </summary>
    public static bool SelectInExplorer(string folder, IReadOnlyList<string> paths)
    {
        if (paths.Count == 1)
        {
            return SelectInExplorer(paths[0]);
        }

        ITEMIDLIST* folderPidl = null;
        var items = new ITEMIDLIST*[paths.Count];
        try
        {
            if (PInvoke.SHParseDisplayName(folder, null, out folderPidl, 0, out _).Failed || folderPidl == null)
            {
                return false;
            }

            var children = new List<nint>(paths.Count);
            for (var i = 0; i < paths.Count; i++)
            {
                if (PInvoke.SHParseDisplayName(paths[i], null, out items[i], 0, out _).Succeeded && items[i] != null)
                {
                    // The last part of an item's full ID list names it inside its folder.
                    children.Add((nint)PInvoke.ILFindLastID(in *items[i]));
                }
            }

            fixed (nint* list = children.ToArray())
            {
                return PInvoke.SHOpenFolderAndSelectItems(in *folderPidl, (uint)children.Count, (ITEMIDLIST**)list, 0).Succeeded;
            }
        }
        finally
        {
            if (folderPidl != null)
            {
                PInvoke.CoTaskMemFree(folderPidl);
            }

            foreach (var item in items)
            {
                if (item != null)
                {
                    PInvoke.CoTaskMemFree(item);
                }
            }
        }
    }

    private static object? CreateItem(string parsingName, Guid iid)
    {
        fixed (char* name = parsingName)
        {
            return PInvoke.SHCreateItemFromParsingName(new PCWSTR(name), null, &iid, out var obj).Succeeded ? obj : null;
        }
    }

    private const string RecycleBinIconKey = @"CLSID\{645FF040-5081-101B-9F08-00AA002F954E}\DefaultIcon";

    /// <summary>
    /// The Recycle Bin's empty or full icon (an HICON to free with <see cref="DestroyIcon"/>, 0
    /// if none), at <paramref name="pixels"/>. Chosen by WacUI rather than read from the bin's
    /// current icon: File Explorer does not always switch that one (an item restored by dragging
    /// it out leaves the full icon). The user's own choice (HKCU) comes first, as in Explorer.
    /// </summary>
    public static nint TryExtractRecycleBinIcon(bool empty, int pixels)
    {
        var value = empty ? "empty" : "full";
        var location =
            Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\" + RecycleBinIconKey)?.GetValue(value) as string
            ?? Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(RecycleBinIconKey)?.GetValue(value) as string;
        if (string.IsNullOrWhiteSpace(location))
        {
            return 0;
        }

        // "C:\WINDOWS\System32\imageres.dll,-55": a file and an index (negative: a resource ID).
        var comma = location.LastIndexOf(',');
        var file = Environment.ExpandEnvironmentVariables((comma > 0 ? location[..comma] : location).Trim().Trim('"'));
        var index = comma > 0 && int.TryParse(location[(comma + 1)..].Trim(), out var parsed) ? parsed : 0;
        if (PInvoke.SHDefExtractIcon(file, index, 0, out var large, out var small, (uint)Math.Clamp(pixels, 16, 256)).Failed)
        {
            large.Dispose();
            small.Dispose();
            return 0;
        }

        small.Dispose();
        var icon = large.DangerousGetHandle();
        large.SetHandleAsInvalid(); // the caller frees it (DestroyIcon)
        return icon;
    }

    public static void DestroyIcon(nint icon)
    {
        if (icon != 0)
        {
            PInvoke.DestroyIcon(new HICON(icon));
        }
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private static ShellImage? ReadPixels(HBITMAP hbitmap)
    {
        BITMAP bm;
        if (PInvoke.GetObject(hbitmap, sizeof(BITMAP), &bm) == 0 || bm.bmBits == null || bm.bmBitsPixel != 32)
        {
            return null;
        }

        var width = bm.bmWidth;
        var height = Math.Abs(bm.bmHeight);
        var stride = width * 4;
        var pixels = new byte[stride * height];
        var src = (byte*)bm.bmBits;

        // DIB sections from the shell are bottom-up: flip while copying.
        for (var y = 0; y < height; y++)
        {
            var srcRow = src + ((long)(height - 1 - y) * bm.bmWidthBytes);
            Marshal.Copy((nint)srcRow, pixels, y * stride, stride);
        }

        // Some icons come without alpha (all zero): treat them as opaque.
        var hasAlpha = false;
        for (var i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] != 0)
            {
                hasAlpha = true;
                break;
            }
        }

        if (!hasAlpha)
        {
            for (var i = 3; i < pixels.Length; i += 4)
            {
                pixels[i] = 255;
            }
        }

        return new ShellImage(width, height, pixels);
    }
}

/// <summary>An item of the Recycle Bin.</summary>
/// <param name="Name">Its original name.</param>
/// <param name="File">The file or folder kept for it in $Recycle.Bin (thumbnails), if any.</param>
/// <param name="Id">Its absolute ID list: its menu, a restore (<see cref="ShellSelection.FromIds"/>).</param>
public sealed record RecycledItem(string Name, string? File, bool IsFolder, DateTime DeletedUtc, DateTime ModifiedUtc, byte[] Id);

/// <summary>An entry of the Start menu's "All apps" (shell:AppsFolder).</summary>
/// <param name="Target">What a classic app's shortcut starts (System.Link.TargetParsingPath); null for Store apps.</param>
/// <param name="Arguments">The shortcut's arguments (System.Link.Arguments).</param>
public sealed record ShellAppEntry(string Name, string Id, string? Target = null, string? Arguments = null);
