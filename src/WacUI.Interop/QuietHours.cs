using System.Runtime.InteropServices;

namespace WacUI.Interop;

/// <summary>
/// "Do not disturb" state of Windows 11, read only. Windows offers no documented API for it
/// (SHQueryUserNotificationState does not see it; FocusSessionManager is a Limited Access
/// Feature), so this reads the shell's WNF state WNF_SHEL_QUIETHOURS_ACTIVE_PROFILE_CHANGED
/// through ntdll: 0 = off, other values = the active profile (1 priority only, 2 alarms only).
/// Undocumented, chosen by the user: every failure means "unknown", never an error.
/// </summary>
public sealed class QuietHours : IDisposable
{
    private const ulong ActiveProfileState = 0x0D83063EA3BF1C75;

    private readonly WnfCallback _callback;
    private nint _subscription;

    private QuietHours(Action<int?> changed)
    {
        _callback = (_, _, _, _, buffer, length) =>
        {
            changed(length >= 4 && buffer != 0 ? Marshal.ReadInt32(buffer) : null);
            return 0;
        };
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int WnfCallback(ulong stateName, uint changeStamp, nint typeId, nint context, nint buffer, uint length);

    /// <summary>The active profile (0 = off), or null when Windows does not answer.</summary>
    public static int? ReadActiveProfile()
    {
        try
        {
            var name = ActiveProfileState;
            var buffer = new byte[16];
            var size = (uint)buffer.Length;
            return NtQueryWnfStateData(ref name, 0, 0, out _, buffer, ref size) == 0 && size >= 4
                ? BitConverter.ToInt32(buffer, 0)
                : null;
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException or MarshalDirectiveException)
        {
            return null;
        }
    }

    /// <summary>Calls <paramref name="changed"/> (on a system thread) whenever the state changes; null if unavailable.</summary>
    public static QuietHours? Watch(Action<int?> changed)
    {
        var watcher = new QuietHours(changed);
        try
        {
            // Subscribe from the current change stamp: only later changes call back.
            var name = ActiveProfileState;
            var size = 16u;
            NtQueryWnfStateData(ref name, 0, 0, out var stamp, new byte[16], ref size);
            if (RtlSubscribeWnfStateChangeNotification(out watcher._subscription, ActiveProfileState, stamp, watcher._callback, 0, 0, 0, 0) == 0)
            {
                return watcher;
            }
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException or MarshalDirectiveException)
        {
        }

        return null;
    }

    public void Dispose()
    {
        if (_subscription != 0)
        {
            RtlUnsubscribeWnfStateChangeNotification(_subscription);
            _subscription = 0;
        }
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryWnfStateData(ref ulong stateName, nint typeId, nint explicitScope, out uint changeStamp, byte[] buffer, ref uint bufferSize);

    [DllImport("ntdll.dll")]
    private static extern int RtlSubscribeWnfStateChangeNotification(
        out nint subscription, ulong stateName, uint changeStamp, WnfCallback callback, nint context, nint typeId, uint serializationGroup, uint unknown);

    [DllImport("ntdll.dll")]
    private static extern int RtlUnsubscribeWnfStateChangeNotification(nint subscription);
}
