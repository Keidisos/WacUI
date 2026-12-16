using Microsoft.Extensions.Logging;
using WacUI.Interop;

namespace WacUI.Core.Notifications;

public interface IDoNotDisturbService
{
    /// <summary>True when "Do not disturb" is on; false when off or unknown.</summary>
    bool IsOn { get; }

    /// <summary>Raised on a system thread.</summary>
    event EventHandler? Changed;
}

/// <summary>
/// Follows Windows' "Do not disturb" (read only; turning it on or off stays in Settings). There
/// is no documented API: see <see cref="QuietHours"/>. Unknown state reads as off.
/// </summary>
public sealed class DoNotDisturbService : IDoNotDisturbService, IDisposable
{
    private readonly ILogger<DoNotDisturbService> _logger;
    private readonly QuietHours? _watcher;
    private volatile bool _isOn;

    public DoNotDisturbService(ILogger<DoNotDisturbService> logger)
    {
        _logger = logger;
        var profile = QuietHours.ReadActiveProfile();
        _isOn = profile is > 0;
        _watcher = QuietHours.Watch(OnChanged);
        logger.LogInformation("Do not disturb: {State}{Watch}",
            profile is null ? "unknown" : _isOn ? $"on (profile {profile})" : "off",
            _watcher is null ? ", changes not followed" : string.Empty);
    }

    public bool IsOn => _isOn;

    public event EventHandler? Changed;

    public void Dispose() => _watcher?.Dispose();

    private void OnChanged(int? profile)
    {
        var isOn = profile is > 0;
        if (isOn == _isOn)
        {
            return;
        }

        _isOn = isOn;
        _logger.LogInformation("Do not disturb: {State}", isOn ? $"on (profile {profile})" : "off");
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
