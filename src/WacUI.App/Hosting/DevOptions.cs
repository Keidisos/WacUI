namespace WacUI.Hosting;

/// <summary>Development command-line switches.</summary>
/// <param name="DryRunSession">--dry-run-session: lock/sleep/restart/shut down/sign out are only logged.</param>
/// <param name="FakeProviders">
/// --fake-providers: simulated battery, Wi-Fi, Bluetooth, brightness and media (the test VM has none) to check the
/// indicators and panels. Sound and power mode stay real.
/// </param>
public sealed record DevOptions(bool DryRunSession, bool FakeProviders = false)
{
    public static DevOptions Parse(IEnumerable<string> args)
    {
        var list = args.ToArray();
        return new(
            DryRunSession: list.Contains("--dry-run-session", StringComparer.OrdinalIgnoreCase),
            FakeProviders: list.Contains("--fake-providers", StringComparer.OrdinalIgnoreCase));
    }
}
