using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.Shell.Common;
using Windows.Win32.UI.WindowsAndMessaging;

namespace WacUI.Interop;

/// <summary>
/// The context menu File Explorer shows for files (IContextMenu, documented Shell API), for
/// one or more items of the same folder: every entry the installed apps add ("Send to", 7-Zip…).
/// Also runs one of its verbs directly ("properties"), and the "Open with" dialog.
/// Call on the UI (STA) thread. While the menu is open, the owner window must pass its
/// messages to <see cref="TryHandleMessage"/> so that submenus ("Send to", "Open with") fill.
/// </summary>
public static unsafe class ShellContextMenu
{
    private const uint FirstCommand = 1;
    private const uint LastCommand = 0x7FFF;
    private const uint CMF_NORMAL = 0x0;
    private const uint CMF_EXTENDEDVERBS = 0x100;
    private const uint CMIC_MASK_UNICODE = 0x4000;
    private const uint CMIC_MASK_PTINVOKE = 0x20000000;
    private const uint CMIC_MASK_ASYNCOK = 0x100000;
    private const int SW_SHOWNORMAL = 1;
    private const uint TPM_RIGHTBUTTON = 0x2;
    private const uint TPM_RETURNCMD = 0x100;

    private const uint WM_DRAWITEM = 0x002B;
    private const uint WM_MEASUREITEM = 0x002C;
    private const uint WM_INITMENUPOPUP = 0x0117;
    private const uint WM_MENUCHAR = 0x0120;

    /// <summary>What went wrong last (for the logs), or null.</summary>
    public static string? LastFailure { get; private set; }

    /// <summary>The menu being shown, for <see cref="TryHandleMessage"/>.</summary>
    private static IContextMenu3? _active;
    private static IContextMenu2? _active2;

    /// <summary>
    /// Shows the menu at a screen point (physical pixels) and runs the chosen entry.
    /// </summary>
    /// <param name="owner">Window that owns the menu and passes its messages to <see cref="TryHandleMessage"/>.</param>
    /// <param name="invokeOwner">Window that owns what the chosen entry opens (a dialog): one that outlives the menu.</param>
    /// <param name="extended">Shift held: the extended entries too ("Copy as path"…).</param>
    public static ShellMenuOutcome Show(nint owner, nint invokeOwner, ShellSelection items, int x, int y, bool extended = false)
    {
        var menu = GetUIObject(items, typeof(IContextMenu).GUID) as IContextMenu;
        if (menu is null)
        {
            return ShellMenuOutcome.Unavailable;
        }

        var hmenu = PInvoke.CreatePopupMenu();
        try
        {
            var filled = menu.QueryContextMenu(hmenu, 0, FirstCommand, LastCommand, CMF_NORMAL | (extended ? CMF_EXTENDEDVERBS : 0));
            if (filled < 0)
            {
                LastFailure = $"QueryContextMenu 0x{filled:X8}";
                return ShellMenuOutcome.Unavailable;
            }

            _active = menu as IContextMenu3;
            _active2 = menu as IContextMenu2;
            PInvoke.SetForegroundWindow(new HWND(owner));
            var chosen = PInvoke.TrackPopupMenuEx(hmenu, TPM_RETURNCMD | TPM_RIGHTBUTTON, x, y, new HWND(owner), null);
            _active = null;
            _active2 = null;
            if (chosen.Value < (int)FirstCommand)
            {
                LastFailure = chosen.Value == 0 ? $"no choice (error {Marshal.GetLastWin32Error()})" : null;
                return ShellMenuOutcome.Dismissed;
            }

            var hr = Invoke(menu, invokeOwner, (nint)(chosen.Value - (int)FirstCommand), null, x, y);
            LastFailure = hr < 0 ? $"InvokeCommand 0x{hr:X8}" : null;
            return ShellMenuOutcome.Chosen;
        }
        finally
        {
            _active = null;
            _active2 = null;
            PInvoke.DestroyMenu(hmenu);
            Marshal.ReleaseComObject(menu);
        }
    }

    /// <summary>Runs a verb of the items' menu, as Explorer does ("properties" shows one dialog for them all).</summary>
    public static bool InvokeVerb(nint owner, ShellSelection items, string verb)
    {
        var menu = GetUIObject(items, typeof(IContextMenu).GUID) as IContextMenu;
        if (menu is null)
        {
            return false;
        }

        var hmenu = PInvoke.CreatePopupMenu();
        try
        {
            // Some handlers only know their verbs once asked for their entries.
            menu.QueryContextMenu(hmenu, 0, FirstCommand, LastCommand, CMF_NORMAL);
            return Invoke(menu, owner, 0, verb, 0, 0) >= 0;
        }
        finally
        {
            PInvoke.DestroyMenu(hmenu);
            Marshal.ReleaseComObject(menu);
        }
    }

    /// <summary>The "Open with" dialog for a file (SHOpenWithDialog): the chosen app opens it.</summary>
    public static bool OpenWith(nint owner, string path)
    {
        fixed (char* file = path)
        {
            var info = new OPENASINFO
            {
                pcszFile = new PCWSTR(file),
                oaifInFlags = OPEN_AS_INFO_FLAGS.OAIF_ALLOW_REGISTRATION | OPEN_AS_INFO_FLAGS.OAIF_REGISTER_EXT | OPEN_AS_INFO_FLAGS.OAIF_EXEC,
            };
            return PInvoke.SHOpenWithDialog(new HWND(owner), &info).Succeeded;
        }
    }

    /// <summary>
    /// Passes the owner window's menu messages to the open menu: its submenus are filled and
    /// drawn by the shell extensions. Returns true when the message was handled.
    /// </summary>
    public static bool TryHandleMessage(uint msg, nint wParam, nint lParam, out nint result)
    {
        result = 0;
        if (msg is not (WM_INITMENUPOPUP or WM_DRAWITEM or WM_MEASUREITEM or WM_MENUCHAR))
        {
            return false;
        }

        if (_active is { } menu3)
        {
            return menu3.HandleMenuMsg2(msg, wParam, lParam, out result) >= 0;
        }

        if (_active2 is { } menu2 && msg != WM_MENUCHAR)
        {
            return menu2.HandleMenuMsg(msg, wParam, lParam) >= 0;
        }

        return false;
    }

    private static int Invoke(IContextMenu menu, nint owner, nint command, string? verb, int x, int y)
    {
        var ansiVerb = verb is null ? command : Marshal.StringToHGlobalAnsi(verb);
        var unicodeVerb = verb is null ? command : Marshal.StringToHGlobalUni(verb);
        try
        {
            var info = new CMINVOKECOMMANDINFOEX
            {
                cbSize = (uint)sizeof(CMINVOKECOMMANDINFOEX),
                fMask = CMIC_MASK_UNICODE | CMIC_MASK_ASYNCOK | (verb is null ? CMIC_MASK_PTINVOKE : 0),
                hwnd = owner,
                lpVerb = ansiVerb,
                lpVerbW = unicodeVerb,
                nShow = SW_SHOWNORMAL,
                ptInvoke = new System.Drawing.Point(x, y),
            };
            return menu.InvokeCommand(&info);
        }
        finally
        {
            if (verb is not null)
            {
                Marshal.FreeHGlobal(ansiVerb);
                Marshal.FreeHGlobal(unicodeVerb);
            }
        }
    }

    /// <summary>
    /// The items' data object, as File Explorer drags them: dropped in a folder, files are
    /// copied or moved, and Recycle Bin items are restored there. A
    /// System.Runtime.InteropServices.ComTypes.IDataObject, or null.
    /// </summary>
    public static object? CreateDataObject(ShellSelection items) =>
        GetUIObject(items, new Guid("0000010e-0000-0000-C000-000000000046"));

    /// <summary>
    /// An object of the items' folder about them (context menu, data object), as File Explorer
    /// gets it: the folder (IShellFolder, through SHBindToParent), for their IDs in it. They
    /// must share one folder.
    /// </summary>
    private static object? GetUIObject(ShellSelection items, Guid iid)
    {
        var pidls = items.Allocate();
        if (pidls is null)
        {
            LastFailure = "parse";
            return null;
        }

        var children = new ITEMIDLIST*[pidls.Length];
        IShellFolderNative? folder = null;
        var stage = "bind to parent";
        try
        {
            for (var i = 0; i < pidls.Length; i++)
            {
                children[i] = PInvoke.ILFindLastID(in *pidls[i]);
            }

            var folderIid = typeof(IShellFolderNative).GUID;
            if (PInvoke.SHBindToParent(pidls[0], &folderIid, out var parent, null).Failed)
            {
                return null;
            }

            folder = (IShellFolderNative)parent;
            stage = "GetUIObjectOf";
            fixed (ITEMIDLIST** list = children)
            {
                var hr = folder.GetUIObjectOf(0, (uint)children.Length, list, &iid, null, out var handler);
                if (hr < 0 || handler == 0)
                {
                    LastFailure = $"GetUIObjectOf 0x{hr:X8}";
                    return null;
                }

                try
                {
                    return Marshal.GetObjectForIUnknown(handler);
                }
                finally
                {
                    Marshal.Release(handler);
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Any refusal from the shell or an extension: nothing, never a crash.
            LastFailure = $"{stage}: {ex.GetType().Name} 0x{ex.HResult:X8}";
            return null;
        }
        finally
        {
            if (folder is not null)
            {
                Marshal.ReleaseComObject(folder);
            }

            ShellSelection.Free(pidls);
        }
    }

    // IContextMenu, IContextMenu2 and IContextMenu3 (shobjidl_core.h), each declared with its
    // whole method list: the folder hands out IContextMenu, the others are asked of it.

    /// <summary>IShellFolder (shobjidl_core.h), up to GetUIObjectOf: the only method used.</summary>
    [ComImport]
    [Guid("000214E6-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellFolderNative
    {
        [PreserveSig]
        int ParseDisplayName(nint hwnd, nint pbc, nint pszDisplayName, nint pchEaten, nint ppidl, nint pdwAttributes);

        [PreserveSig]
        int EnumObjects(nint hwnd, uint grfFlags, nint ppenumIDList);

        [PreserveSig]
        int BindToObject(nint pidl, nint pbc, nint riid, nint ppv);

        [PreserveSig]
        int BindToStorage(nint pidl, nint pbc, nint riid, nint ppv);

        [PreserveSig]
        int CompareIDs(nint lParam, nint pidl1, nint pidl2);

        [PreserveSig]
        int CreateViewObject(nint hwndOwner, nint riid, nint ppv);

        [PreserveSig]
        int GetAttributesOf(uint cidl, nint apidl, nint rgfInOut);

        [PreserveSig]
        int GetUIObjectOf(nint hwndOwner, uint cidl, ITEMIDLIST** apidl, Guid* riid, uint* rgfReserved, out nint ppv);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CMINVOKECOMMANDINFOEX
    {
        public uint cbSize;
        public uint fMask;
        public nint hwnd;
        public nint lpVerb;
        public nint lpParameters;
        public nint lpDirectory;
        public int nShow;
        public uint dwHotKey;
        public nint hIcon;
        public nint lpTitle;
        public nint lpVerbW;
        public nint lpParametersW;
        public nint lpDirectoryW;
        public nint lpTitleW;
        public System.Drawing.Point ptInvoke;
    }

    [ComImport]
    [Guid("000214e4-0000-0000-c000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu
    {
        [PreserveSig]
        int QueryContextMenu(nint hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);

        [PreserveSig]
        int InvokeCommand(CMINVOKECOMMANDINFOEX* pici);

        [PreserveSig]
        int GetCommandString(nuint idCmd, uint uType, nint pReserved, nint pszName, uint cchMax);
    }

    [ComImport]
    [Guid("000214f4-0000-0000-c000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu2
    {
        [PreserveSig]
        int QueryContextMenu(nint hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);

        [PreserveSig]
        int InvokeCommand(CMINVOKECOMMANDINFOEX* pici);

        [PreserveSig]
        int GetCommandString(nuint idCmd, uint uType, nint pReserved, nint pszName, uint cchMax);

        [PreserveSig]
        int HandleMenuMsg(uint uMsg, nint wParam, nint lParam);
    }

    [ComImport]
    [Guid("bcfce0a0-ec17-11d0-8d10-00a0c90f2719")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu3
    {
        [PreserveSig]
        int QueryContextMenu(nint hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint uFlags);

        [PreserveSig]
        int InvokeCommand(CMINVOKECOMMANDINFOEX* pici);

        [PreserveSig]
        int GetCommandString(nuint idCmd, uint uType, nint pReserved, nint pszName, uint cchMax);

        [PreserveSig]
        int HandleMenuMsg(uint uMsg, nint wParam, nint lParam);

        [PreserveSig]
        int HandleMenuMsg2(uint uMsg, nint wParam, nint lParam, out nint plResult);
    }
}

/// <summary>How File Explorer's menu ended.</summary>
public enum ShellMenuOutcome
{
    /// <summary>The shell gave no menu for these items (see <see cref="ShellContextMenu.LastFailure"/>).</summary>
    Unavailable,

    /// <summary>Closed without a choice.</summary>
    Dismissed,

    /// <summary>An entry was chosen and run.</summary>
    Chosen,
}
