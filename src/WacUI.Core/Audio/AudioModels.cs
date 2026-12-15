namespace WacUI.Core.Audio;

public sealed record AudioDevice(string Id, string Name);

/// <param name="Volume">Master volume of the default output, 0..1.</param>
public sealed record AudioState(
    bool HasDevice,
    float Volume,
    bool IsMuted,
    string? DefaultDeviceId,
    IReadOnlyList<AudioDevice> Devices)
{
    public static AudioState NoDevice { get; } = new(false, 0, false, null, Array.Empty<AudioDevice>());

    /// <summary>0 = muted or silent, then 1..3 sound waves (menu-bar icon).</summary>
    public int IconLevel => !HasDevice || IsMuted || Volume <= 0.001f ? 0
        : Volume < 0.34f ? 1
        : Volume < 0.67f ? 2
        : 3;

    public int VolumePercent => (int)Math.Round(Volume * 100);
}

public interface IAudioService
{
    AudioState Current { get; }

    /// <summary>Raised on any thread when volume, mute, default device or device list changes.</summary>
    event EventHandler<AudioState>? Changed;

    void SetVolume(float volume);

    void SetMuted(bool muted);

    /// <summary>Makes a device the default output. Returns false if Windows refused it.</summary>
    bool SetDefaultDevice(string deviceId);
}
