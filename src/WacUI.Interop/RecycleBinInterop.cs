using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;

namespace WacUI.Interop;

/// <summary>Recycle Bin state and emptying (documented shell APIs).</summary>
public static class RecycleBinInterop
{
    /// <summary>Number of items in the Recycle Bins of all drives, or null if unknown.</summary>
    public static long? TryGetItemCount()
    {
        var info = new SHQUERYRBINFO { cbSize = (uint)Marshal.SizeOf<SHQUERYRBINFO>() };
        return PInvoke.SHQueryRecycleBin(null, ref info).Succeeded ? info.i64NumItems : null;
    }

    /// <summary>
    /// Empties the Recycle Bin. Windows shows its own confirmation, progress and sound;
    /// returns false if the user cancelled or it failed.
    /// </summary>
    public static bool Empty(nint ownerHwnd) =>
        PInvoke.SHEmptyRecycleBin(new HWND(ownerHwnd), (string?)null, 0).Succeeded;
}
