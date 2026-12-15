using Microsoft.Extensions.Logging;

namespace WacUI.Core.Taskbar;

/// <summary>Used until the taskbar is actually hidden (phase 4): nothing to restore.</summary>
public sealed class NullTaskbarGuard(ILogger<NullTaskbarGuard> logger) : ITaskbarGuard
{
    public void Restore()
    {
        try
        {
            logger.LogDebug("Taskbar restore requested: taskbar was never modified, nothing to do");
        }
        catch
        {
            // Never throw from a restore path.
        }
    }
}
