using InstantReplay.Buffer;

namespace InstantReplay.Tests;

public class ReplayBufferTests
{
    const long S = 10_000_000;
    const long Aac = 1024 * S / 48000;

    static void Fill(ReplayBuffer b, double fromSecond, double seconds)
    {
        long start = (long)(fromSecond * S);
        for (int i = 0; i < seconds * 60; i++) b.AddVideo(new EncodedPacket(new byte[10], start + i * S / 60, S / 60, i % 60 == 0));
        for (int i = 0; i < seconds * 48000 / 1024; i++) b.AddAudio(new EncodedPacket(new byte[4], start + i * 1024L * S / 48000, Aac, true));
    }

    static ReplayBuffer Filled(double seconds, double length = 300)
    {
        var b = new ReplayBuffer(TimeSpan.FromSeconds(length));
        Fill(b, 0, seconds);
        return b;
    }

    [Fact]
    public void Snapshot_StartsAtLastKeyframeAtOrBeforeWindowStart()
    {
        var s = Filled(400).Snapshot((long)(399.5 * S))!;
        Assert.True(s.Video[0].IsKey);
        Assert.Equal(99 * S, s.Start);
        Assert.InRange(s.End - s.Start, 300 * S, 301 * S);
    }

    [Fact]
    public void Snapshot_EndsAtRequestedTime()
    {
        long end = (long)(399.7 * S);
        var s = Filled(400).Snapshot(end)!;
        Assert.InRange(s.Video[^1].Pts, end - S / 60, end);
        Assert.InRange(s.Audio[^1].Pts, end - 2 * Aac, end);
    }

    [Fact]
    public void Snapshot_ShorterThanLength_ReturnsEverything()
    {
        var s = Filled(8).Snapshot(8 * S)!;
        Assert.Equal(480, s.Video.Count);
        Assert.Equal(0, s.Start);
    }

    [Fact]
    public void Snapshot_Empty_ReturnsNull()
    {
        Assert.Null(new ReplayBuffer(TimeSpan.FromMinutes(5)).Snapshot(S));
        Assert.Null(Filled(8).Snapshot(-S));
    }

    [Fact]
    public void Snapshot_AudioCoversVideoRange()
    {
        var s = Filled(400).Snapshot((long)(399.5 * S))!;
        Assert.InRange(s.Audio[0].Pts, s.Start, s.Start + Aac + 1);
        Assert.InRange(s.Audio[^1].Pts + Aac, s.End - Aac, s.End + Aac);
    }

    [Fact]
    public void Snapshot_StaysValidWhileBufferKeepsEvicting()
    {
        var b = Filled(20, 10);
        var s = b.Snapshot(20 * S)!;
        int count = s.Video.Count;
        long first = s.Video[0].Pts;
        Fill(b, 20, 60);
        Assert.Equal(count, s.Video.Count);
        Assert.Equal(first, s.Video[0].Pts);
    }

    [Fact]
    public void Eviction_KeepsAtMostLengthPlusTwoSeconds()
    {
        var b = Filled(100, 10);
        Assert.InRange(b.Bytes, 10 * 60 * 10, 12 * 60 * 10 + 12 * 47 * 4);
    }

    [Fact]
    public void Length_ShortenedEvictsNow_LengthenedKeepsExisting()
    {
        var b = Filled(100, 60);
        b.Length = TimeSpan.FromSeconds(10);
        Assert.InRange(b.Bytes, 10 * 60 * 10, 12 * 60 * 10 + 12 * 47 * 4);
        b.Length = TimeSpan.FromSeconds(60);
        Fill(b, 100, 30);
        var s = b.Snapshot(130 * S)!;
        Assert.InRange(s.End - s.Start, 40 * S, 42 * S);
    }

    [Fact]
    public void Clear_DropsPreviousFootage()
    {
        var b = Filled(60);
        b.Clear();
        Assert.Equal(0, b.Bytes);
        Fill(b, 3660, 5);
        var s = b.Snapshot(3665 * S)!;
        Assert.Equal(3660 * S, s.Start);
    }

    [Fact]
    public void VideoBeforeTheFirstKeyframe_IsNotKept()
    {
        var b = new ReplayBuffer(TimeSpan.FromSeconds(10));
        b.AddVideo(new EncodedPacket(new byte[10], 0, 1, false));
        Assert.Null(b.Snapshot(S));
    }

    [Fact]
    public void AudioAlone_DoesNotGrowForever()
    {
        var b = new ReplayBuffer(TimeSpan.FromSeconds(10));
        for (int i = 0; i < 100 * 47; i++) b.AddAudio(new EncodedPacket(new byte[4], i * Aac, Aac, true));
        Assert.True(b.Bytes <= 12 * 47 * 4 + 8);
    }
}
