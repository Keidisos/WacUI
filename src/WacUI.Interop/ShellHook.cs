using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Memory;

namespace WacUI.Interop;

/// <summary>
/// Shell hook window (RegisterShellHookWindow, documented but "not intended for general use"):
/// answers HSHELL_GETMINRECT so Windows animates minimising/restoring windows towards a
/// rectangle of ours (the Dock icon) instead of the taskbar button. Experimental and isolated:
/// unregister it and Windows goes back to its own behaviour.
/// </summary>
public sealed unsafe class ShellHook : IDisposable
{
    private const int HSHELL_GETMINRECT = 5;

    private readonly HWND _hwnd;
    private bool _registered;

    public ShellHook(nint hwnd)
    {
        _hwnd = new HWND(hwnd);
        Message = PInvoke.RegisterWindowMessage("SHELLHOOK");
    }

    /// <summary>Message id the shell sends to the hook window (handle it in the window procedure).</summary>
    public uint Message { get; }

    public bool Register()
    {
        _registered = PInvoke.RegisterShellHookWindow(_hwnd);
        return _registered;
    }

    /// <summary>
    /// Handles the shell message. For HSHELL_GETMINRECT, asks <paramref name="target"/> for the
    /// rectangle of the window being minimised or restored; returns true when it was answered.
    /// </summary>
    public bool TryHandle(uint msg, nint wParam, nint lParam, Func<nint, PixelRect?> target, out nint result)
    {
        result = 0;
        if (msg != Message || (int)wParam != HSHELL_GETMINRECT || lParam == 0)
        {
            return false;
        }

        // The structure is the system's: never trust the pointer blindly (a bad write would
        // crash WacUI past every handler).
        if (!IsWritable(lParam, sizeof(SHELLHOOKINFO)))
        {
            return false;
        }

        var info = (SHELLHOOKINFO*)lParam;
        if (target(info->hwnd) is not { IsEmpty: false } rect)
        {
            return false;
        }

        info->rc = new RECT(rect.Left, rect.Top, rect.Right, rect.Bottom);
        result = 1;
        return true;
    }

    private static bool IsWritable(nint address, int size)
    {
        MEMORY_BASIC_INFORMATION mbi;
        if (PInvoke.VirtualQuery((void*)address, &mbi, (nuint)sizeof(MEMORY_BASIC_INFORMATION)) == 0)
        {
            return false;
        }

        const PAGE_PROTECTION_FLAGS writable = PAGE_PROTECTION_FLAGS.PAGE_READWRITE | PAGE_PROTECTION_FLAGS.PAGE_WRITECOPY
            | PAGE_PROTECTION_FLAGS.PAGE_EXECUTE_READWRITE | PAGE_PROTECTION_FLAGS.PAGE_EXECUTE_WRITECOPY;
        var end = (nuint)address + (nuint)size;
        var regionEnd = (nuint)mbi.BaseAddress + mbi.RegionSize;
        return mbi.State == VIRTUAL_ALLOCATION_TYPE.MEM_COMMIT
            && (mbi.Protect & writable) != 0
            && (mbi.Protect & PAGE_PROTECTION_FLAGS.PAGE_GUARD) == 0
            && end <= regionEnd;
    }

    public void Dispose()
    {
        if (_registered)
        {
            PInvoke.DeregisterShellHookWindow(_hwnd);
            _registered = false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SHELLHOOKINFO
    {
        public nint hwnd;
        public RECT rc;
    }
}
