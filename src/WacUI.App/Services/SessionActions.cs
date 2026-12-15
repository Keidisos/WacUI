using System.ComponentModel;
using Microsoft.Extensions.Logging;
using WacUI.Core.Session;
using WacUI.Hosting;
using WacUI.Interop;

namespace WacUI.Services;

/// <summary>
/// Executes the WacUI menu's session commands. With --dry-run-session (development),
/// actions are only logged, so the menu can be tested without locking or rebooting.
/// </summary>
public sealed class SessionActions(DevOptions options, ILogger<SessionActions> logger) : ISessionActions
{
    private readonly Lazy<bool> _sleepSupported = new(() =>
    {
        var supported = SessionPower.IsSleepSupported();
        logger.LogInformation("Sleep supported by the firmware: {Supported}", supported);
        return supported;
    });

    public bool IsAvailable(SessionAction action) =>
        action != SessionAction.Sleep || _sleepSupported.Value;

    public bool Execute(SessionAction action)
    {
        if (!IsAvailable(action))
        {
            logger.LogWarning("Session action {Action} is not available on this computer", action);
            return false;
        }

        if (options.DryRunSession)
        {
            logger.LogWarning("DRY RUN: session action {Action} not executed", action);
            return true;
        }

        logger.LogInformation("Executing session action {Action}", action);
        try
        {
            switch (action)
            {
                case SessionAction.Lock: SessionPower.Lock(); break;
                case SessionAction.Sleep: SessionPower.Sleep(); break;
                case SessionAction.Restart: SessionPower.Restart(); break;
                case SessionAction.ShutDown: SessionPower.ShutDown(); break;
                case SessionAction.SignOut: SessionPower.SignOut(); break;
                default: throw new ArgumentOutOfRangeException(nameof(action), action, null);
            }
            return true;
        }
        catch (Win32Exception ex)
        {
            logger.LogError(ex, "Windows refused session action {Action}", action);
            return false;
        }
    }
}
