namespace WacUI.Core.Session;

public enum SessionAction
{
    Lock,
    Sleep,
    Restart,
    ShutDown,
    SignOut,
}

/// <summary>Windows session/power commands of the WacUI menu.</summary>
public interface ISessionActions
{
    /// <summary>Executes the action. Returns false (and logs) if Windows refused it.</summary>
    bool Execute(SessionAction action);
}

public static class SessionActionInfo
{
    /// <summary>Actions that end the session or the machine and therefore need a confirmation.</summary>
    public static bool RequiresConfirmation(SessionAction action) =>
        action is SessionAction.Restart or SessionAction.ShutDown or SessionAction.SignOut;
}
