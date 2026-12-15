namespace WacUI.Core.Taskbar;

/// <summary>
/// Owns the Windows taskbar state while WacUI runs. <see cref="Restore"/> is called on
/// normal exit and from every crash/session-ending path, so it must be idempotent,
/// thread-safe and must never throw.
/// </summary>
public interface ITaskbarGuard
{
    void Restore();
}
