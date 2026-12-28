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
        var buffer = new ReplayBuffer(TimeSpan.FromMinutes(1));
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
        Assert.Equal(["Replay_2026-12-28_16-21-31.mp4", "Replay_2026-12-28_16-21-31_2.mp4"], files.Select(Path.GetFileName).Order(StringComparer.OrdinalIgnoreCase).OrderBy(f => f!.Length));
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
}
