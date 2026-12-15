using WacUI.Core.Audio;

namespace WacUI.Core.Tests.Audio;

public sealed class AudioStateTests
{
    private static AudioState State(float volume, bool muted = false) =>
        new(true, volume, muted, "id", [new AudioDevice("id", "Speakers")]);

    [Theory]
    [InlineData(0f, 0)]
    [InlineData(0.0005f, 0)]
    [InlineData(0.05f, 1)]
    [InlineData(0.33f, 1)]
    [InlineData(0.34f, 2)]
    [InlineData(0.66f, 2)]
    [InlineData(0.67f, 3)]
    [InlineData(1f, 3)]
    public void IconLevel_FollowsVolume(float volume, int expected) =>
        Assert.Equal(expected, State(volume).IconLevel);

    [Fact]
    public void IconLevel_IsZeroWhenMuted() =>
        Assert.Equal(0, State(0.8f, muted: true).IconLevel);

    [Fact]
    public void IconLevel_IsZeroWithoutDevice() =>
        Assert.Equal(0, AudioState.NoDevice.IconLevel);

    [Theory]
    [InlineData(0.504f, 50)]
    [InlineData(0.996f, 100)]
    [InlineData(1f, 100)]
    public void VolumePercent_IsRounded(float volume, int expected) =>
        Assert.Equal(expected, State(volume).VolumePercent);
}
