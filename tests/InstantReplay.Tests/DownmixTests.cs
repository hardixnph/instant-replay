using InstantReplay.Audio;

namespace InstantReplay.Tests;

public class DownmixTests
{
    // Stereo games and music on a surround headset must stay at full level.
    [Fact]
    public void FrontChannels_KeepFullLevel()
    {
        Assert.Equal([8192, -8192], Downmix.ToStereo([0.25f, -0.25f], 2));
        Assert.Equal([8192, -8192], Downmix.ToStereo([0.25f, -0.25f, 0, 0, 0, 0, 0, 0], 8));
    }

    [Fact]
    public void Mono_PlaysOnBothSides() => Assert.Equal([8192, 8192], Downmix.ToStereo([0.25f], 1));

    [Fact]
    public void Centre_GoesToBothSides() => Assert.Equal([5793, 5793], Downmix.ToStereo([0, 0, 0.25f, 0, 0, 0], 6));

    [Fact]
    public void Surrounds_StayOnTheirSide()
    {
        Assert.Equal([5793, 0], Downmix.ToStereo([0, 0, 0, 0, 0.25f, 0, 0, 0], 8));
        Assert.Equal([0, 5793], Downmix.ToStereo([0, 0, 0, 0, 0, 0, 0, 0.25f], 8));
        Assert.Equal([5793, 0], Downmix.ToStereo([0, 0, 0.25f, 0], 4));
    }

    [Fact]
    public void Loud_IsLimitedNotWrapped() => Assert.Equal([32767, -32768], Downmix.ToStereo([1.5f, -1.5f], 2));
}
