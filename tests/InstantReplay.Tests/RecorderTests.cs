using System.Globalization;
using InstantReplay.Config;

namespace InstantReplay.Tests;

[Collection("Hardware"), Trait("Category", "Hardware")]
public class RecorderTests(ITestOutputHelper output) : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "InstantReplayTests", Guid.NewGuid().ToString("N"));

    Settings Settings => Settings.Default with { SaveFolder = root, Minutes = 1, BitrateMbps = 10 };

    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }

    static double Length(string file, string stream = "v") => double.Parse(TestTools.Probe(file, stream, "duration"), CultureInfo.InvariantCulture);

    [Fact]
    public async Task Resume_StartsWithEmptyBuffer()
    {
        using var r = new Recorder(Settings);
        r.Start();
        await Task.Delay(3000);
        r.Pause();
        Assert.Equal(RecorderState.Paused, r.State);
        await Assert.ThrowsAsync<InvalidOperationException>(r.SaveAsync);
        await Task.Delay(1000);
        r.Start();
        await Task.Delay(3000);
        Assert.InRange(Length(await r.SaveAsync()), 2, 4);
    }

    [Fact]
    public async Task Saving_KeepsRecordingSmoothlyAndEndsAtTheKeypress()
    {
        using var r = new Recorder(Settings);
        r.Start();
        await Task.Delay(3000);
        string first = await r.SaveAsync();
        await Task.Delay(1000);
        string second = await r.SaveAsync();
        Assert.Equal(0, r.SkippedFrames);
        foreach (string file in new[] { first, second })
        {
            double video = Length(file), audio = Length(file, "a");
            int frames = int.Parse(TestTools.Probe(file, "v", "nb_frames"));
            output.WriteLine($"{Path.GetFileName(file)}: video {video:0.000} s, audio {audio:0.000} s, {frames} frames");
            Assert.InRange(audio, video - 0.1, video + 0.1);
            Assert.InRange(frames, video * 60 - 2, video * 60 + 2);
        }
        Assert.InRange(Length(second) - Length(first), 0.9, 2.5);
    }

    [Fact]
    public async Task CaptureFault_KeepsAudioAndBuffer()
    {
        using var r = new Recorder(Settings);
        r.Start();
        await Task.Delay(2000);
        r.Video!.Capture.Restart("test");
        await Task.Delay(1500);
        Assert.Equal(2, r.Video.Capture.SessionsStarted);
        string file = await r.SaveAsync();
        Assert.InRange(Length(file), 3, 4.5);
        Assert.InRange(int.Parse(TestTools.Probe(file, "v", "nb_frames")), Length(file) * 60 - 3, Length(file) * 60 + 3);
    }

    [Fact]
    public async Task GraphicsFault_RebuildsVideoAndKeepsBuffer()
    {
        using var r = new Recorder(Settings);
        r.Start();
        await Task.Delay(2000);
        var broken = r.Video!;
        r.OnVideoFault(broken, new Exception("test"));
        await Task.Delay(2000);
        Assert.NotSame(broken, r.Video);
        Assert.Equal(RecorderState.Recording, r.State);
        string file = await r.SaveAsync();
        Assert.InRange(Length(file), 3, 5.5);
        Assert.InRange(Length(file, "a"), 3, 5.5);
        Assert.Equal("", TestTools.Run("ffmpeg", "-v", "error", "-i", file, "-f", "null", "-"));
    }

    [Fact]
    public async Task Apply_LengthKeepsFootage_QualityRestartsIt()
    {
        using var r = new Recorder(Settings);
        string? message = null;
        r.StateChanged += (_, m) => message = m;
        r.Start();
        await Task.Delay(2500);
        r.Apply(Settings with { Minutes = 2 });
        Assert.InRange(Length(await r.SaveAsync()), 2, 4);
        r.Apply(Settings with { Minutes = 2, Fps = 30 });
        Assert.Equal("Buffer restarted", message);
        await Task.Delay(1500);
        string file = await r.SaveAsync();
        Assert.InRange(Length(file), 0.8, 2.2);
        Assert.InRange(int.Parse(TestTools.Probe(file, "v", "nb_frames")), Length(file) * 30 - 2, Length(file) * 30 + 2);
    }
}
