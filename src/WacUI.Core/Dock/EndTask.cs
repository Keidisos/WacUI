using System.Security;
using Microsoft.Win32;

namespace WacUI.Core.Dock;

/// <summary>
/// "End task" in the Dock menu, as the Windows 11 taskbar offers it once turned on in
/// Settings › System › For developers. It ends the app's processes at once, without asking it
/// to close (unsaved work is lost), like Task Manager.
/// </summary>
public static class EndTask
{
    private const string SettingsKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\TaskbarDeveloperSettings";
    private const string SettingsValue = "TaskbarEndTask";

    /// <summary>
    /// Processes that must never be ended from the Dock: the shell (File Explorer's windows
    /// belong to it), the frame host shared by Store apps, and the other parts of the desktop.
    /// </summary>
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer.exe",
        "ApplicationFrameHost.exe",
        "ShellExperienceHost.exe",
        "StartMenuExperienceHost.exe",
        "SearchHost.exe",
        "TextInputHost.exe",
        "sihost.exe",
        "dwm.exe",
        "csrss.exe",
        "winlogon.exe",
        "lsass.exe",
        "svchost.exe",
    };

    /// <summary>True when Windows' own "End task" setting is on: the Dock offers it only then, like the taskbar.</summary>
    public static bool IsEnabledInWindows()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(SettingsKey);
            return key?.GetValue(SettingsValue) is int value && value != 0;
        }
        catch (Exception ex) when (ex is SecurityException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// The processes to end for an app's windows, each once. A process whose executable is
    /// unknown (WacUI cannot even read it) or protected is left alone, and so is WacUI.
    /// </summary>
    public static IReadOnlyList<uint> SelectProcesses(IEnumerable<(uint ProcessId, string? Path)> processes, uint ownProcessId) =>
        processes
            .Where(p => p.ProcessId > 4 && p.ProcessId != ownProcessId && !IsProtected(p.Path))
            .Select(p => p.ProcessId)
            .Distinct()
            .ToList();

    public static bool IsProtected(string? path)
    {
        var name = Path.GetFileName(path);
        return string.IsNullOrEmpty(name) || Protected.Contains(name);
    }
}
