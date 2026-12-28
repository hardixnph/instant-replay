using InstantReplay.Audio;

namespace InstantReplay.Tests;

public class AudioTimelineTests
{
    const long S = 10_000_000;
    readonly List<short> sound = [];
    readonly List<long> times = [];

    AudioTimeline Create(long start = 0)
    {
        var t = new AudioTimeline(start);
        t.Block += (block, pts) => { Assert.Equal(2048, block.Length); sound.AddRange(block); times.Add(pts); };
        return t;
    }

    static short[] Tone(int frames, short value = 1000) => [.. Enumerable.Repeat(value, frames * 2)];

    [Fact]
    public void Silence_ProducesContinuousZeroBlocks()
    {
        var t = Create(5 * S);
        for (int ms = 0; ms <= 180_000; ms += 10) t.Advance(5 * S + ms * 10_000L);
        Assert.InRange(times.Count * 1024 / 48000.0, 179.7, 179.9);
        for (int i = 0; i < times.Count; i++) Assert.Equal(5 * S + i * 1024L * S / 48000, times[i]);
        Assert.All(sound, v => Assert.Equal(0, v));
    }

    [Fact]
    public void SoundAfterSilence_LandsAtItsTimestamp()
    {
        var t = Create();
        for (int ms = 0; ms <= 60_050; ms += 10) t.Advance(ms * 10_000L);
        t.Write(60 * S, Tone(4800));
        t.Advance(61 * S);
        int first = sound.FindIndex(v => v != 0) / 2;
        Assert.InRange(first, 60 * 48000 - 48, 60 * 48000 + 48);
    }

    [Fact]
    public void SmallJitter_IsNotFilled()
    {
        var t = Create();
        for (int i = 0; i < 200; i++) t.Write(i * S / 100 + (i % 2 == 0 ? 0 : 90_000), Tone(480));
        t.Advance(2 * S);
        Assert.NotEmpty(sound);
        Assert.All(sound, v => Assert.Equal(1000, v));
    }

    [Fact]
    public void LargeGap_IsFilledWithSilence()
    {
        var t = Create();
        t.Write(0, Tone(4800));
        t.Write(S / 2, Tone(4800, 2000));
        t.Advance(S);
        Assert.Equal(1000, sound[4799 * 2]);
        Assert.Equal(0, sound[4800 * 2]);
        Assert.Equal(0, sound[23999 * 2]);
        Assert.Equal(2000, sound[24000 * 2]);
    }

    [Fact]
    public void OverlappingWrite_IsTrimmed()
    {
        var t = Create();
        t.Write(0, Tone(9600));
        t.Write(S / 10, Tone(9600, 2000)); // its first 0.1 s overlaps
        t.Advance(S);
        Assert.Equal(1000, sound[9599 * 2]);
        Assert.Equal(2000, sound[9600 * 2]);
        Assert.Equal(2000, sound[14399 * 2]);
        Assert.Equal(0, sound[14400 * 2]);
    }

    [Fact]
    public void SoundFromBeforeTheStart_IsIgnored()
    {
        var t = Create(S);
        t.Write(0, Tone(4800));
        t.Advance(2 * S);
        Assert.All(sound, v => Assert.Equal(0, v));
    }
}
