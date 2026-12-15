using System.ComponentModel;
using System.Diagnostics;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;

namespace WacUI.Interop;

/// <summary>Starts background helper processes of WacUI.</summary>
public static unsafe class HelperProcess
{
    /// <summary>
    /// Starts <paramref name="exe"/> with <paramref name="arguments"/> at below-normal priority,
    /// without the "app starting" busy cursor that Windows shows while a new GUI process starts
    /// (Process.Start cannot ask for STARTF_FORCEOFFFEEDBACK).
    /// </summary>
    /// <returns>The process, or null when it has already exited.</returns>
    public static Process? Start(string exe, string arguments)
    {
        var commandLine = $"\"{exe}\" {arguments}\0".ToCharArray();
        var startup = new STARTUPINFOW
        {
            cb = (uint)sizeof(STARTUPINFOW),
            dwFlags = STARTUPINFOW_FLAGS.STARTF_FORCEOFFFEEDBACK,
        };
        PROCESS_INFORMATION info;
        fixed (char* app = exe)
        fixed (char* line = commandLine)
        {
            if (!PInvoke.CreateProcess(app, line, null, null, false,
                    PROCESS_CREATION_FLAGS.BELOW_NORMAL_PRIORITY_CLASS, null, null, &startup, &info))
            {
                throw new Win32Exception();
            }
        }

        try
        {
            // The handle is still open, so the id cannot name another process yet.
            return Process.GetProcessById((int)info.dwProcessId);
        }
        catch (ArgumentException)
        {
            return null; // already exited
        }
        finally
        {
            PInvoke.CloseHandle(info.hThread);
            PInvoke.CloseHandle(info.hProcess);
        }
    }
}
