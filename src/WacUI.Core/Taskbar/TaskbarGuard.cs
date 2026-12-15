using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using WacUI.Interop;

namespace WacUI.Core.Taskbar;

/// <summary>Drives the Windows taskbar (abstracted for tests).</summary>
public interface ITaskbarControl
{
    /// <summary>Current auto-hide setting, or null when there is no taskbar (Explorer not running).</summary>
    bool? GetAutoHide();

    bool SetAutoHide(bool autoHide);

    /// <summary>Shows or hides every taskbar window; returns how many there were.</summary>
    int SetVisible(bool visible);
}

/// <summary>Where the user's own taskbar setting is kept while WacUI has changed it.</summary>
public interface ITaskbarStateStore
{
    bool? LoadInitialAutoHide();

    void SaveInitialAutoHide(bool autoHide);

    void Clear();
}

public sealed class TaskbarControl : ITaskbarControl
{
    public bool? GetAutoHide() => TaskbarWindows.GetAutoHide();

    public bool SetAutoHide(bool autoHide) => TaskbarWindows.SetAutoHide(autoHide);

    public int SetVisible(bool visible) => TaskbarWindows.SetVisible(visible);
}

/// <summary>
/// HKCU\Software\WacUI, value TaskbarInitialAutoHide (DWORD), also read by
/// tools/restore-taskbar.ps1. Present only while WacUI has changed the taskbar.
/// </summary>
public sealed class RegistryTaskbarStateStore : ITaskbarStateStore
{
    public const string ValueName = "TaskbarInitialAutoHide";

    public bool? LoadInitialAutoHide()
    {
        using var key = Registry.CurrentUser.OpenSubKey(AppIdentity.RegistryKeyPath);
        return key?.GetValue(ValueName) is int value ? value != 0 : null;
    }

    public void SaveInitialAutoHide(bool autoHide)
    {
        using var key = Registry.CurrentUser.CreateSubKey(AppIdentity.RegistryKeyPath);
        key.SetValue(ValueName, autoHide ? 1 : 0, RegistryValueKind.DWord);
    }

    public void Clear()
    {
        using var key = Registry.CurrentUser.OpenSubKey(AppIdentity.RegistryKeyPath, writable: true);
        key?.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}

/// <summary>
/// Hides the Windows taskbar while WacUI runs and always gives it back. Hiding combines the
/// documented auto-hide setting (maximised windows then use the whole screen) with hiding the
/// taskbar windows (no 2 px strip popping the taskbar up where the Dock comes back). The
/// user's own auto-hide setting is saved before the first change and survives crashes: the
/// next run, <see cref="Restore"/>, --restore-taskbar or tools/restore-taskbar.ps1 puts it back.
/// Thread-safe; <see cref="Restore"/> never throws (it runs from crash handlers).
/// </summary>
public sealed class TaskbarGuard(ITaskbarControl control, ITaskbarStateStore store, ILogger<TaskbarGuard> logger) : ITaskbarGuard
{
    private readonly object _gate = new();

    public bool IsHidden { get; private set; }

    /// <summary>Hides the taskbar. Returns false if there is no taskbar to hide.</summary>
    public bool Hide()
    {
        lock (_gate)
        {
            // A saved value means a previous run did not restore (crash): it holds the
            // user's real setting, the current one is WacUI's.
            var saved = store.LoadInitialAutoHide();
            if (saved is null)
            {
                var current = control.GetAutoHide();
                if (current is null)
                {
                    logger.LogWarning("No Windows taskbar found (is Explorer running?): nothing to hide");
                    return false;
                }

                store.SaveInitialAutoHide(current.Value);
                saved = current;
            }

            control.SetAutoHide(true);
            var count = control.SetVisible(false);
            IsHidden = true;
            logger.LogInformation("Windows taskbar hidden ({Count} window(s); user's auto-hide setting: {AutoHide})", count, saved);
            return true;
        }
    }

    /// <summary>Hides it again after Explorer restarted or showed it (only while hidden).</summary>
    public void Reapply(string reason)
    {
        lock (_gate)
        {
            if (!IsHidden)
            {
                return;
            }

            control.SetAutoHide(true);
            var count = control.SetVisible(false);
            logger.LogInformation("Windows taskbar hidden again ({Reason}, {Count} window(s))", reason, count);
        }
    }

    public void Restore()
    {
        try
        {
            lock (_gate)
            {
                var saved = store.LoadInitialAutoHide();
                if (saved is { } autoHide)
                {
                    control.SetAutoHide(autoHide);
                }

                var count = control.SetVisible(true);
                if (saved is not null || IsHidden)
                {
                    store.Clear();
                    logger.LogInformation("Windows taskbar restored ({Count} window(s), auto-hide {AutoHide})", count, saved);
                }
                else
                {
                    logger.LogDebug("Taskbar restore requested: WacUI had not changed it");
                }

                IsHidden = false;
            }
        }
        catch (Exception ex)
        {
            try
            {
                logger.LogError(ex, "Taskbar restore failed: run tools/restore-taskbar.ps1");
            }
            catch
            {
                // Never throw from a restore path.
            }
        }
    }
}
