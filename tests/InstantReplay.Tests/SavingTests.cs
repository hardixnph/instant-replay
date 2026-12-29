using System.Globalization;
using InstantReplay.Buffer;
using InstantReplay.Capture;
using InstantReplay.Encoding;
using InstantReplay.Saving;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Color4 = Vortice.Mathematics.Color4;

namespace InstantReplay.Tests;

/// <summary>Three real encoded seconds, starting at an arbitrary clock time. The picture turns white and a tone starts at 1.0 s.</summary>
public class ClipFixture
{
    const long S = 10_000_000, Origin = 1234 * S;
    internal readonly ReplaySnapshot Snapshot;
    internal readonly VideoFormat Format;
    internal readonly byte[] AudioConfig;

    public ClipFixture()
    {
        var size = new Size(1280, 720);
        var buffer = new ReplayBuffer(TimeSpan.FromMinutes(1), Path.Combine(Path.GetTempPath(), "InstantReplayTests", "clip"));
        using var device = Gpu.CreateDevice();
        using var scaler = new FrameScaler(device, size);
        using var texture = device.CreateTexture2D(new Texture2DDescription(Vortice.DXGI.Format.B8G8R8A8_UNorm, 1280, 720, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource));
        using var view = device.CreateRenderTargetView(texture);
        using (var encoder = new H264Encoder(device, size, 60, 10))
        {
            encoder.PacketReady += buffer.AddVideo;
            for (int i = 0; i < 180; i++)
            {
                float v = i < 60 ? 0 : 1;
                device.ImmediateContext.ClearRenderTargetView(view, new Color4(v, v, v, 1));
                encoder.Encode(scaler.Convert(texture, size), Origin + i * S / 60);
                Thread.Sleep(6);
            }
            encoder.Drain();
            Format = new VideoFormat(size, 60, encoder.SequenceHeader);
        }
        using (var aac = new AacEncoder())
        {
            aac.PacketReady += buffer.AddAudio;
            for (int b = 0; b < 145; b++)
            {
                var block = new short[2048];
                for (int i = 0; i < 1024; i++)
                    if (b * 1024 + i >= 48000) block[i * 2] = block[i * 2 + 1] = (short)(12000 * Math.Sin(2 * Math.PI * i / 32));
                aac.Encode(block, Origin + b * 1024L * S / 48000);
            }
            AudioConfig = aac.AudioConfig;
        }
        Snapshot = buffer.Snapshot(Origin + 3 * S)!;
    }
}

[Collection("Hardware"), Trait("Category", "Hardware")]
public class SavingTests(ClipFixture clip, ITestOutputHelper output) : IClassFixture<ClipFixture>, IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "InstantReplayTests", Guid.NewGuid().ToString("N"));
    static readonly DateTime At = new(2026, 12, 28, 16, 21, 31);

    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }

    Task<string> Save(ReplaySaver saver, byte[]? audioConfig = null, ReplaySnapshot? snapshot = null) =>
        saver.SaveAsync(snapshot ?? clip.Snapshot, clip.Format, audioConfig ?? clip.AudioConfig, root, "Game", At);

    static double Seconds(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    [Fact]
    public async Task TwoSavesInOneSecond_GetDifferentNames()
    {
        var saver = new ReplaySaver();
        var files = await Task.WhenAll(Save(saver), Save(saver));
        Assert.Equal(["Game-2026-12-28_16-21-31.mp4", "Game-2026-12-28_16-21-31_2.mp4"], files.Select(Path.GetFileName).Order(StringComparer.OrdinalIgnoreCase).OrderBy(f => f!.Length));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(root, "Game")).Length);
    }

    [Fact]
    public async Task FailedWrite_LeavesNoMp4()
    {
        var saver = new ReplaySaver();
        await Assert.ThrowsAnyAsync<Exception>(() => Save(saver, audioConfig: []));
        Assert.Empty(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
        Assert.True(File.Exists(await Save(saver))); // the next save still works
    }

    [Fact]
    public async Task SavedClip_HasMatchingAudioAndVideo()
    {
        string file = await Save(new ReplaySaver());
        Assert.Equal("h264", TestTools.Probe(file, "v", "codec_name"));
        Assert.Equal("aac", TestTools.Probe(file, "a", "codec_name"));
        Assert.Equal("180", TestTools.Probe(file, "v", "nb_frames"));
        Assert.Equal("60/1", TestTools.Probe(file, "v", "avg_frame_rate"));
        double video = Seconds(TestTools.Probe(file, "v", "duration")), audio = Seconds(TestTools.Probe(file, "a", "duration"));
        Assert.InRange(video, 2.98, 3.02);
        Assert.InRange(audio, video - 0.05, video + 0.05);
    }

    [Fact]
    public async Task SavedClip_DecodesWithoutErrors() =>
        Assert.Equal("", TestTools.Run("ffmpeg", "-v", "error", "-i", await Save(new ReplaySaver()), "-f", "null", "-"));

    [Fact]
    public async Task SoundAndPicture_LineUp()
    {
        string file = await Save(new ReplaySaver());
        string wav = Path.Combine(root, "a.raw");
        TestTools.Run("ffmpeg", "-v", "error", "-i", file, "-af", "aresample=async=1:first_pts=0", "-f", "s16le", "-ac", "1", "-ar", "48000", wav);
        var bytes = File.ReadAllBytes(wav);
        int first = Enumerable.Range(0, bytes.Length / 2).First(i => Math.Abs((int)BitConverter.ToInt16(bytes, i * 2)) > 5000);
        output.WriteLine($"tone starts at {first / 48.0:0.0} ms");
        Assert.InRange(first / 48000.0, 0.985, 1.015);
        Assert.InRange(TestTools.FrameColour(file, 0.95).R, 0, 12);
        Assert.InRange(TestTools.FrameColour(file, 1.02).R, 240, 255);
    }

    [Fact]
    public async Task ClipWithoutSound_IsStillSaved()
    {
        string file = await Save(new ReplaySaver(), snapshot: clip.Snapshot with { Audio = [] });
        Assert.Equal("180", TestTools.Probe(file, "v", "nb_frames"));
        Assert.Equal("", TestTools.Probe(file, "a", "codec_name"));
    }

    /// <summary>A minute of footage at the size of 50 Mbps, made of real frames with filler added.</summary>
    ReplaySnapshot Long(int seconds, int frameSize, Func<long, bool> hasVideo, Func<long, bool> hasAudio, ReplayBuffer buffer)
    {
        const long S = 10_000_000;
        var frames = clip.Snapshot.Video.Select(p => { var d = new byte[p.Length]; p.Read(d); return d; }).ToArray();
        var sound = new byte[clip.Snapshot.Audio[50].Length];
        clip.Snapshot.Audio[50].Read(sound);
        int a = 0;
        for (int i = 0; i < seconds * 60; i++)
        {
            long time = i * S / 60;
            byte[] frame = frames[i % 180], data = new byte[Math.Max(frame.Length + 6, frameSize)];
            frame.CopyTo(data, 0);
            data.AsSpan(frame.Length).Fill(0xFF);
            new byte[] { 0, 0, 0, 1, 0x0C }.CopyTo(data, frame.Length);
            data[^1] = 0x80;
            if (hasVideo(time / S)) buffer.AddVideo(new EncodedPacket(data, time, S / 60, i % 60 == 0));
            for (; a * 1024L * S / 48000 <= time; a++)
                if (hasAudio(time / S)) buffer.AddAudio(new EncodedPacket(sound, a * 1024L * S / 48000, 1024 * S / 48000, true));
        }
        return buffer.Snapshot(seconds * S)!;
    }

    [Fact]
    public async Task SavingALongClip_NeedsLittleMemory()
    {
        using var buffer = new ReplayBuffer(TimeSpan.FromMinutes(5), Path.Combine(root, "buffer"));
        using var footage = Long(60, 104_000, _ => true, _ => true, buffer);
        GC.Collect();
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        long before = me.PrivateMemorySize64, peak = 0;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var save = Save(new ReplaySaver(), snapshot: footage);
        while (!save.IsCompleted)
        {
            me.Refresh();
            peak = Math.Max(peak, me.PrivateMemorySize64);
            await Task.Delay(5);
        }
        string file = await save;
        output.WriteLine($"{new FileInfo(file).Length >> 20} MB saved in {watch.ElapsedMilliseconds} ms, {(peak - before) >> 20} MB more memory");
        Assert.True(new FileInfo(file).Length > 300 << 20);
        Assert.True(peak - before < 100 << 20);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ClipWithALongHole_IsSavedWithoutHanging(bool videoMissing, bool audioMissing)
    {
        using var buffer = new ReplayBuffer(TimeSpan.FromMinutes(5), Path.Combine(root, "buffer"));
        static bool Hole(long second) => second is >= 5 and < 25;
        using var footage = Long(30, 20_000, s => !(videoMissing && Hole(s)), s => !(audioMissing && Hole(s)), buffer);
        string file = await Save(new ReplaySaver(), snapshot: footage).WaitAsync(TimeSpan.FromSeconds(15));
        Assert.InRange(Seconds(TestTools.Probe(file, "v", "duration")), 29.9, 30.1);
        Assert.InRange(Seconds(TestTools.Probe(file, "a", "duration")), 29.9, 30.1);
    }

    [Fact]
    public void CanSaveTo_NeedsAFolderThatCanBeWritten()
    {
        string folder = Path.Combine(root, "new");
        Assert.True(ReplaySaver.CanSaveTo(folder));
        Assert.Empty(Directory.GetFileSystemEntries(folder)); // the check leaves nothing behind
        string file = Path.Combine(root, "file");
        File.WriteAllText(file, "");
        Assert.False(ReplaySaver.CanSaveTo(file));
    }
}
