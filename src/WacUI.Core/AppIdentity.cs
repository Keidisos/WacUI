namespace WacUI.Core;

/// <summary>Names shared between WacUI and its tooling scripts (tools/*.ps1).</summary>
public static class AppIdentity
{
    public const string AppName = "WacUI";

    /// <summary>Named mutex that guarantees a single WacUI instance per session.</summary>
    public const string SingleInstanceMutexName = @"Local\WacUI.SingleInstance";

    /// <summary>Named event signalled by tools/run-dev.ps1 -Stop to request a clean exit.</summary>
    public const string ShutdownEventName = @"Local\WacUI.Shutdown";

    /// <summary>The only registry key WacUI writes to (besides the optional Run entry).</summary>
    public const string RegistryKeyPath = @"Software\WacUI";
}
