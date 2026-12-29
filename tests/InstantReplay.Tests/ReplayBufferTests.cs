using System.Security.AccessControl;
using System.Security.Principal;
using InstantReplay.Buffer;

namespace InstantReplay.Tests;

public class ReplayBufferTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "InstantReplayTests", Guid.NewGuid().ToString("N"));
    readonly List<ReplayBuffer> open = [];

    public void Dispose()
    {
        foreach (var b in open) b.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    ReplayBuffer New(double seconds, int chunkSize = 4096)
    {
        var b = new ReplayBuffer(TimeSpan.FromSeconds(seconds), folder, chunkSize);
        open.Add(b);
        return b;
    }

    string[] Files => Directory.GetFiles(folder);

    const long S = 10_000_000;
    const long Aac = 1024 * S / 48000;

    static void Fill(ReplayBuffer b, double fromSecond, double seconds)
    {
        long start = (long)(fromSecond * S);
        for (int i = 0; i < seconds * 60; i++) b.AddVideo(new EncodedPacket(new byte[10], start + i * S / 60, S / 60, i % 60 == 0));
        for (int i = 0; i < seconds * 48000 / 1024; i++) b.AddAudio(new EncodedPacket(new byte[4], start + i * 1024L * S / 48000, Aac, true));
    }

    ReplayBuffer Filled(double seconds, double length = 300)
    {
        var b = New(length);
        Fill(b, 0, seconds);
        return b;
    }

    [Fact]
    public void Snapshot_StartsAtLastKeyframeAtOrBeforeWindowStart()
    {
        using var s = Filled(400).Snapshot((long)(399.5 * S))!;
        Assert.True(s.Video[0].IsKey);
        Assert.Equal(99 * S, s.Start);
        Assert.InRange(s.End - s.Start, 300 * S, 301 * S);
    }

    [Fact]
    public void Snapshot_EndsAtRequestedTime()
    {
        long end = (long)(399.7 * S);
        using var s = Filled(400).Snapshot(end)!;
        Assert.InRange(s.Video[^1].Pts, end - S / 60, end);
        Assert.InRange(s.Audio[^1].Pts, end - 2 * Aac, end);
    }

    [Fact]
    public void Snapshot_ShorterThanLength_ReturnsEverything()
    {
        using var s = Filled(8).Snapshot(8 * S)!;
        Assert.Equal(480, s.Video.Count);
        Assert.Equal(0, s.Start);
    }

    [Fact]
    public void Snapshot_Empty_ReturnsNull()
    {
        Assert.Null(New(300).Snapshot(S));
        Assert.Null(Filled(8).Snapshot(-S));
    }

    [Fact]
    public void Snapshot_AudioCoversVideoRange()
    {
        using var s = Filled(400).Snapshot((long)(399.5 * S))!;
        Assert.InRange(s.Audio[0].Pts, s.Start, s.Start + Aac + 1);
        Assert.InRange(s.Audio[^1].Pts + Aac, s.End - Aac, s.End + Aac);
    }

    [Fact]
    public void Snapshot_StaysValidWhileBufferKeepsEvicting()
    {
        var b = Filled(20, 10);
        using var s = b.Snapshot(20 * S)!;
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
        using var s = b.Snapshot(130 * S)!;
        Assert.InRange(s.End - s.Start, 40 * S, 42 * S);
    }

    [Fact]
    public void Clear_DropsPreviousFootage()
    {
        var b = Filled(60);
        b.Clear();
        Assert.Equal(0, b.Bytes);
        Fill(b, 3660, 5);
        using var s = b.Snapshot(3665 * S)!;
        Assert.Equal(3660 * S, s.Start);
    }

    [Fact]
    public void VideoBeforeTheFirstKeyframe_IsNotKept()
    {
        var b = New(10);
        b.AddVideo(new EncodedPacket(new byte[10], 0, 1, false));
        Assert.Null(b.Snapshot(S));
    }

    [Fact]
    public void AudioAlone_DoesNotGrowForever()
    {
        var b = New(10);
        for (int i = 0; i < 100 * 47; i++) b.AddAudio(new EncodedPacket(new byte[4], i * Aac, Aac, true));
        Assert.True(b.Bytes <= 12 * 47 * 4 + 8);
    }

    static EncodedPacket Marked(int i, int size) => new(Enumerable.Repeat((byte)i, size).ToArray(), i * S / 60, S / 60, i % 60 == 0);

    static byte[] Read(StoredPacket p) { var data = new byte[p.Length]; p.Read(data); return data; }

    /// <summary>Five minutes at high quality is almost 2 GB, so it must not sit in memory.</summary>
    [Fact]
    public void Footage_IsOnDiskNotInMemory()
    {
        var b = New(300, 32 << 20);
        var packet = new byte[100_000];
        long before = GC.GetTotalMemory(true), allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 2000; i++) b.AddVideo(new EncodedPacket(packet, i * S / 60, S / 60, i % 60 == 0));
        Assert.True(GC.GetTotalMemory(true) - before < 2_000_000);
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - allocated < 4_000_000);
        Assert.Equal(200_000_000, b.Bytes);
        Assert.InRange(Files.Length, 6, 8);
    }

    [Fact]
    public void SavedFootage_IsExactlyWhatCameIn()
    {
        var b = New(300, 10_000);
        for (int i = 0; i < 240; i++) b.AddVideo(Marked(i, 500 + i));
        using var s = b.Snapshot(4 * S)!;
        Assert.Equal(240, s.Video.Count);
        for (int i = 0; i < 240; i++) Assert.Equal(Marked(i, 500 + i).Data.ToArray(), Read(s.Video[i]));
    }

    [Fact]
    public void PacketLargerThanAFile_IsKept()
    {
        var b = New(300, 1000);
        b.AddVideo(Marked(0, 5000));
        b.AddVideo(Marked(1, 10));
        using var s = b.Snapshot(S)!;
        Assert.Equal(5000, Read(s.Video[0]).Length);
        Assert.Equal([1], Read(s.Video[1]).Distinct());
    }

    [Fact]
    public void OldFiles_AreDeletedAsFootageExpires()
    {
        var b = New(2, 10_000);
        for (int i = 0; i < 6000; i++) b.AddVideo(Marked(i % 250, 1000) with { Pts = i * S / 60, IsKey = i % 60 == 0 });
        Assert.InRange(Files.Length, 12, 30); // about 4 s of 60 kB/s in 10 kB files
    }

    [Fact]
    public void Save_CanFinishAfterTheBufferIsCleared_ThenFilesGo()
    {
        var b = New(300, 10_000);
        for (int i = 0; i < 120; i++) b.AddVideo(Marked(i, 1000));
        var s = b.Snapshot(2 * S)!;
        b.Clear();
        for (int i = 0; i < 120; i++) Assert.Equal([(byte)i], Read(s.Video[i]).Distinct());
        s.Dispose();
        Assert.Empty(Files);
    }

    [Fact]
    public void LeftoversFromACrash_AreRemovedAtStart()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "old.replaybuffer"), "x");
        File.WriteAllText(Path.Combine(folder, "keep.txt"), "x");
        New(300);
        Assert.Equal(["keep.txt"], Files.Select(Path.GetFileName));
    }

    [Fact]
    public void DiskProblem_IsReportedOnceAndRecordingResumesAtAKeyframe()
    {
        var b = New(300, 10_000);
        var problems = new List<string>();
        b.Problem += problems.Add;
        for (int i = 0; i < 5; i++) b.AddVideo(Marked(i, 1000));
        string moved = folder + "x";
        b.Clear();
        Directory.Move(folder, moved);
        File.WriteAllText(folder, ""); // a file where the folder should be: nothing can be written
        for (int i = 60; i < 180; i++) b.AddVideo(Marked(i, 1000));
        Assert.Single(problems);
        File.Delete(folder);
        Directory.Move(moved, folder);
        for (int i = 200; i < 300; i++) b.AddVideo(Marked(i, 1000));
        using var s = b.Snapshot(5 * S)!;
        Assert.Equal(240 * S / 60, s.Start);
    }

    /// <summary>On a nearly full drive some writes work and others do not.</summary>
    [Fact]
    public void DiskProblem_ThatComesAndGoes_IsReportedOnce()
    {
        var b = New(300, 1);
        var problems = new List<string>();
        b.Problem += problems.Add;
        var directory = Directory.CreateDirectory(folder);
        var deny = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateFiles, AccessControlType.Deny);
        for (int i = 0; i < 5; i++)
        {
            var security = directory.GetAccessControl();
            security.AddAccessRule(deny);
            directory.SetAccessControl(security);
            b.AddVideo(Marked(i * 60, 1000));
            security.RemoveAccessRule(deny);
            directory.SetAccessControl(security);
            b.AddAudio(new EncodedPacket(new byte[4], i * S, Aac, true));
        }
        Assert.Single(problems);
    }
}
