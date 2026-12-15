namespace WacUI.Hosting;

/// <summary>Development command-line switches.</summary>
/// <param name="DryRunSession">--dry-run-session: lock/sleep/restart/shut down/sign out are only logged.</param>
public sealed record DevOptions(bool DryRunSession)
{
    public static DevOptions Parse(IEnumerable<string> args) =>
        new(DryRunSession: args.Contains("--dry-run-session", StringComparer.OrdinalIgnoreCase));
}
