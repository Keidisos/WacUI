using System.Reflection;

namespace WacUI;

internal static class AppInfo
{
    /// <summary>Full informational version, e.g. "0.1.0+3f2a9c1…" (commit added by the SDK).</summary>
    public static string Version { get; } =
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "0.0.0";

    /// <summary>Version without build metadata, e.g. "0.1.0".</summary>
    public static string DisplayVersion { get; } = Version.Split('+')[0];
}
