using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using WacUI.Core.Common;
using WacUI.Interop;

namespace WacUI.Core.Audio;

/// <summary>
/// Default output volume, mute and device list through Core Audio (NAudio), driven by
/// endpoint notifications (no polling). Switching the default output uses the undocumented
/// IPolicyConfig interface (see <see cref="AudioPolicyConfig"/>).
/// <para>
/// Core Audio waits for a volume callback in progress before it lets an endpoint go: the
/// callback therefore never waits for the lock (it schedules a refresh instead), and an
/// endpoint that stops being the default is released outside the lock. Otherwise switching
/// the output could hang the refresh for good, and WacUI no longer followed Windows.
/// </para>
/// <para>
/// While the output changes Windows may briefly fail to give the endpoints: the refresh then
/// keeps the last state and reads again a few times, rather than showing "no output".
/// </para>
/// </summary>
public sealed class AudioService : IAudioService, IDisposable
{
    /// <summary>Reads again this many times, ever later, when Windows fails to give the endpoints.</summary>
    private const int MaxRetries = 8;

    private readonly ILogger<AudioService> _logger;
    private readonly object _gate = new();
    private readonly MMDeviceEnumerator _enumerator;
    private readonly NotificationClient _client;
    private readonly CoalescedAction _refresh;
    private MMDevice? _device;
    private AudioState _current = AudioState.NoDevice;
    private int _failures;
    private bool _disposed;

    public AudioService(ILogger<AudioService> logger)
    {
        _logger = logger;
        _refresh = new CoalescedAction(Refresh, TimeSpan.FromMilliseconds(150));
        _enumerator = new MMDeviceEnumerator();
        _client = new NotificationClient(_refresh);
        _enumerator.RegisterEndpointNotificationCallback(_client);
        Refresh();
        _logger.LogInformation(
            "Audio: {Count} output(s), default {Device}, volume {Volume} %, muted {Muted}",
            _current.Devices.Count, DeviceName(_current, _current.DefaultDeviceId), _current.VolumePercent, _current.IsMuted);
    }

    public AudioState Current
    {
        get { lock (_gate) { return _current; } }
    }

    public event EventHandler<AudioState>? Changed;

    public void SetVolume(float volume)
    {
        lock (_gate)
        {
            if (_device is null)
            {
                return;
            }

            try
            {
                _device.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(volume, 0f, 1f);
                if (volume > 0 && _device.AudioEndpointVolume.Mute)
                {
                    _device.AudioEndpointVolume.Mute = false;
                }
            }
            catch (COMException ex)
            {
                _logger.LogWarning(ex, "Could not set the volume");
            }
        }
    }

    public void SetMuted(bool muted)
    {
        lock (_gate)
        {
            if (_device is null)
            {
                return;
            }

            try
            {
                _device.AudioEndpointVolume.Mute = muted;
            }
            catch (COMException ex)
            {
                _logger.LogWarning(ex, "Could not change mute");
            }
        }
    }

    public bool SetDefaultDevice(string deviceId)
    {
        var ok = AudioPolicyConfig.TrySetDefaultEndpoint(deviceId);
        var current = Current;
        if (ok)
        {
            _logger.LogInformation("Default output set to {Device}", DeviceName(current, deviceId));
        }
        else
        {
            _logger.LogWarning("IPolicyConfig refused to set {Device} as default output", DeviceName(current, deviceId));
        }

        _refresh.Request();
        return ok;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Release(ReplaceDevice(null));
            try
            {
                _enumerator.UnregisterEndpointNotificationCallback(_client);
            }
            catch (COMException)
            {
            }

            _enumerator.Dispose();
        }
    }

    private void Refresh()
    {
        AudioState state;
        var released = new List<MMDevice>();
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            List<AudioDevice>? devices = null;
            try
            {
                devices = ReadDevices();
                if (_enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
                {
                    var next = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                    if (next.ID == _device?.ID)
                    {
                        next.Dispose();
                    }
                    else
                    {
                        Add(released, ReplaceDevice(next));
                    }
                }
                else
                {
                    Add(released, ReplaceDevice(null));
                }

                state = _device is null
                    ? AudioState.NoDevice with { Devices = devices }
                    : new AudioState(
                        true,
                        _device.AudioEndpointVolume.MasterVolumeLevelScalar,
                        _device.AudioEndpointVolume.Mute,
                        _device.ID,
                        devices);

                if (_failures > 0)
                {
                    _logger.LogInformation("Audio endpoints read again after {Count} failed attempt(s)", _failures);
                    _failures = 0;
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidOperationException or ArgumentException)
            {
                // Typically Windows rebuilding the endpoints while the output changes. Let go of the
                // followed endpoint (it may be stale) and read again shortly, still showing the
                // last state: a single failure used to leave "no output" until the next change.
                _failures++;
                Add(released, ReplaceDevice(null));
                if (_failures <= MaxRetries)
                {
                    if (_failures == 1)
                    {
                        _logger.LogWarning(ex, "Could not read the audio endpoints (0x{Code:X8}): retrying", ex.HResult);
                    }

                    ScheduleRetry(_failures);
                    state = _current;
                }
                else
                {
                    // Still list the outputs if Windows gave them: another one can be chosen.
                    _logger.LogWarning(ex, "Could not read the audio endpoints after {Count} attempts", _failures);
                    state = AudioState.NoDevice with { Devices = devices ?? [] };
                    _failures = 0;
                }
            }

            var deviceChanged = state.DefaultDeviceId != _current.DefaultDeviceId || state.Devices.Count != _current.Devices.Count;
            _current = state;
            if (deviceChanged)
            {
                _logger.LogInformation("Audio output: {Device} ({Count} available)", DeviceName(state, state.DefaultDeviceId), state.Devices.Count);
            }
        }

        released.ForEach(Release);
        Changed?.Invoke(this, state);
    }

    /// <summary>The active outputs, sorted by name; one that cannot be read (being removed) is left out.</summary>
    private List<AudioDevice> ReadDevices()
    {
        var devices = new List<AudioDevice>();
        foreach (var device in _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (device)
            {
                try
                {
                    devices.Add(new AudioDevice(device.ID, device.FriendlyName));
                }
                catch (COMException ex)
                {
                    _logger.LogDebug(ex, "Audio: skipped an endpoint that could not be read");
                }
            }
        }

        devices.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        return devices;
    }

    private void ScheduleRetry(int attempt) =>
        _ = Task.Delay(TimeSpan.FromMilliseconds(250 * attempt)).ContinueWith(_ => _refresh.Request(), TaskScheduler.Default);

    private static void Add(List<MMDevice> list, MMDevice? device)
    {
        if (device is not null)
        {
            list.Add(device);
        }
    }

    /// <summary>Makes <paramref name="next"/> the followed endpoint; returns the previous one, to release outside the lock.</summary>
    private MMDevice? ReplaceDevice(MMDevice? next)
    {
        var previous = _device;
        _device = null;
        if (previous is not null)
        {
            try
            {
                previous.AudioEndpointVolume.OnVolumeNotification -= OnVolumeNotification;
            }
            catch (COMException ex)
            {
                // Already gone: its notifications stop with it.
                _logger.LogDebug(ex, "Audio: could not unsubscribe from an endpoint");
            }
        }

        if (next is not null)
        {
            // Set before subscribing: if that fails, the caller's catch lets this endpoint go too.
            _device = next;
            _device.AudioEndpointVolume.OnVolumeNotification += OnVolumeNotification;
        }

        return previous;
    }

    /// <summary>Releases an endpoint (unregisters its volume callback, which waits for one in progress).</summary>
    private void Release(MMDevice? device)
    {
        try
        {
            device?.Dispose();
        }
        catch (COMException ex)
        {
            _logger.LogDebug(ex, "Audio: could not release an endpoint");
        }
    }

    private void OnVolumeNotification(AudioVolumeNotificationData data)
    {
        AudioState state;
        // Called by Core Audio: never wait here (see the class remarks). Busy: the refresh
        // running now, or the one scheduled, reads the new volume.
        if (!Monitor.TryEnter(_gate))
        {
            _refresh.Request();
            return;
        }

        try
        {
            if (_disposed || _device is null)
            {
                return;
            }

            state = _current with { Volume = data.MasterVolume, IsMuted = data.Muted };
            if (state == _current)
            {
                return;
            }

            _current = state;
        }
        finally
        {
            Monitor.Exit(_gate);
        }

        Changed?.Invoke(this, state);
    }

    private static string DeviceName(AudioState state, string? id) =>
        state.Devices.FirstOrDefault(d => d.Id == id)?.Name ?? "(none)";

    /// <summary>Endpoint notifications: never call back into Core Audio from here, just schedule a refresh.</summary>
    private sealed class NotificationClient(CoalescedAction refresh) : IMMNotificationClient
    {
        public void OnDeviceStateChanged(string deviceId, DeviceState newState) => refresh.Request();

        public void OnDeviceAdded(string pwstrDeviceId) => refresh.Request();

        public void OnDeviceRemoved(string deviceId) => refresh.Request();

        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
        {
            if (flow == DataFlow.Render)
            {
                refresh.Request();
            }
        }

        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key)
        {
        }
    }
}
