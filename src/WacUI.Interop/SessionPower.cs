using System.ComponentModel;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security;
using Windows.Win32.System.Shutdown;

namespace WacUI.Interop;

/// <summary>Lock, sleep, restart, shut down and sign out, without administrator rights.</summary>
public static unsafe class SessionPower
{
    // Fast startup ("hybrid shutdown"), like Start > Power > Shut down.
    private const EXIT_WINDOWS_FLAGS EWX_HYBRID_SHUTDOWN = (EXIT_WINDOWS_FLAGS)0x00400000;

    private const SHUTDOWN_REASON PlannedReason =
        SHUTDOWN_REASON.SHTDN_REASON_MAJOR_OTHER |
        SHUTDOWN_REASON.SHTDN_REASON_MINOR_OTHER |
        SHUTDOWN_REASON.SHTDN_REASON_FLAG_PLANNED;

    public static void Lock()
    {
        if (!PInvoke.LockWorkStation())
        {
            throw new Win32Exception();
        }
    }

    /// <summary>
    /// True if the firmware supports a sleep state (S1-S3 or modern standby).
    /// Virtual machines often support none, like the Start menu which then hides "Sleep".
    /// </summary>
    public static bool IsSleepSupported()
    {
        if (!PInvoke.GetPwrCapabilities(out var caps))
        {
            return true; // Unknown: let Windows decide when the user asks.
        }
        return caps.SystemS1 || caps.SystemS2 || caps.SystemS3 || caps.AoAc;
    }

    public static void Sleep()
    {
        EnableShutdownPrivilege();
        // bHibernate = false: sleep (S3 / modern standby), not hibernate.
        if (!PInvoke.SetSuspendState(false, false, false))
        {
            throw new Win32Exception();
        }
    }

    public static void Restart() => Exit(EXIT_WINDOWS_FLAGS.EWX_REBOOT);

    public static void ShutDown() =>
        Exit(EXIT_WINDOWS_FLAGS.EWX_SHUTDOWN | EXIT_WINDOWS_FLAGS.EWX_POWEROFF | EWX_HYBRID_SHUTDOWN);

    public static void SignOut() => Exit(EXIT_WINDOWS_FLAGS.EWX_LOGOFF);

    private static void Exit(EXIT_WINDOWS_FLAGS flags)
    {
        if (flags != EXIT_WINDOWS_FLAGS.EWX_LOGOFF)
        {
            EnableShutdownPrivilege();
        }
        if (!PInvoke.ExitWindowsEx(flags, PlannedReason))
        {
            throw new Win32Exception();
        }
    }

    /// <summary>SeShutdownPrivilege is held by standard users but disabled by default.</summary>
    private static void EnableShutdownPrivilege()
    {
        if (!PInvoke.OpenProcessToken(
                PInvoke.GetCurrentProcess_SafeHandle(),
                TOKEN_ACCESS_MASK.TOKEN_ADJUST_PRIVILEGES | TOKEN_ACCESS_MASK.TOKEN_QUERY,
                out var token))
        {
            throw new Win32Exception();
        }

        using (token)
        {
            if (!PInvoke.LookupPrivilegeValue(null, PInvoke.SE_SHUTDOWN_NAME, out var luid))
            {
                throw new Win32Exception();
            }

            var privileges = new TOKEN_PRIVILEGES { PrivilegeCount = 1 };
            privileges.Privileges[0] = new LUID_AND_ATTRIBUTES
            {
                Luid = luid,
                Attributes = TOKEN_PRIVILEGES_ATTRIBUTES.SE_PRIVILEGE_ENABLED,
            };

            if (!PInvoke.AdjustTokenPrivileges(new HANDLE(token.DangerousGetHandle()), false, &privileges, 0, null, null))
            {
                throw new Win32Exception();
            }
        }
    }
}
