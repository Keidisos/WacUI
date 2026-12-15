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
/// </summary>
public sealed class AudioService : IAudioService, IDisposable
{
    private readonly ILogger<AudioService> _logger;
    private readonly object _gate = new();
    private readonly MMDeviceEnumerator _enumerator;
    private readonly NotificationClient _client;
    private readonly CoalescedAction _refresh;
    private MMDevice? _device;
    private AudioState _current = AudioState.NoDevice;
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
            ReplaceDevice(null);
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
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                var devices = new List<AudioDevice>();
                foreach (var device in _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                {
                    using (device)
                    {
                        devices.Add(new AudioDevice(device.ID, device.FriendlyName));
                    }
                }

                devices.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));

                if (_enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
                {
                    var next = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                    if (next.ID == _device?.ID)
                    {
                        next.Dispose();
                    }
                    else
                    {
                        ReplaceDevice(next);
                    }
                }
                else
                {
                    ReplaceDevice(null);
                }

                state = _device is null
                    ? AudioState.NoDevice with { Devices = devices }
                    : new AudioState(
                        true,
                        _device.AudioEndpointVolume.MasterVolumeLevelScalar,
                        _device.AudioEndpointVolume.Mute,
                        _device.ID,
                        devices);
            }
            catch (COMException ex)
            {
                _logger.LogWarning(ex, "Could not read the audio endpoints");
                state = AudioState.NoDevice;
            }

            var deviceChanged = state.DefaultDeviceId != _current.DefaultDeviceId || state.Devices.Count != _current.Devices.Count;
            _current = state;
            if (deviceChanged)
            {
                _logger.LogInformation("Audio output: {Device} ({Count} available)", DeviceName(state, state.DefaultDeviceId), state.Devices.Count);
            }
        }

        Changed?.Invoke(this, state);
    }

    private void ReplaceDevice(MMDevice? next)
    {
        if (_device is not null)
        {
            _device.AudioEndpointVolume.OnVolumeNotification -= OnVolumeNotification;
            _device.Dispose();
        }

        _device = next;
        if (_device is not null)
        {
            _device.AudioEndpointVolume.OnVolumeNotification += OnVolumeNotification;
        }
    }

    private void OnVolumeNotification(AudioVolumeNotificationData data)
    {
        AudioState state;
        lock (_gate)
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
