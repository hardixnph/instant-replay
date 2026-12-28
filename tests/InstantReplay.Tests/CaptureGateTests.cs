using System.Drawing;
using InstantReplay.Buffer;
using InstantReplay.Capture;
using InstantReplay.Encoding;
using InstantReplay.Saving;

namespace InstantReplay.Tests;

[Collection("Hardware"), Trait("Category", "Hardware"), Trait("Screen", "TakesOver")]
public class CaptureGateTests(ITestOutputHelper output)
{
    [Fact]
    public void SwitchingWindows_NeverStallsCapture()
    {
        using var a = new Stimulus("--title A --position 60,60 --seconds 60");
        using var b = new Stimulus("--title B --position 1200,300 --seconds 60");
        using var device = Gpu.CreateDevice();
        using var capture = new ScreenCapture(device);
        var times = Record(capture);
        capture.Start();
        Thread.Sleep(1000);
        int switched = 0;
        for (int i = 0; i < 20; i++)
        {
            var target = i % 2 == 0 ? a : b;
            target.BringToFront();
            Thread.Sleep(1000);
            if (Stimulus.GetForegroundWindow() == target.Window) switched++;
        }
        long[] all; lock (times) all = [.. times];
        double maxGapMs = TestTools.MaxGapMs(all);
        output.WriteLine($"switches {switched}/20, frames {all.Length}, longest gap {maxGapMs:0.0} ms");
        Assert.Equal(20, switched);
        Assert.True(maxGapMs <= 100, $"longest capture gap {maxGapMs} ms");
        Assert.Equal(1, capture.SessionsStarted);
    }

    [Fact]
    public void FullscreenSwitches_RecoverQuickly()
    {
        using var background = new Stimulus("--title Behind --position 60,60 --seconds 180");
        using var device = Gpu.CreateDevice();
        using var capture = new ScreenCapture(device);
        var times = Record(capture);
        capture.Start();
        Thread.Sleep(1000);
        double maxGapSameModeMs = 0, maxGapModeChangeMs = 0;
        foreach (string size in new[] { "2560x1440", "1920x1080" })
        {
            for (int i = 0; i < 5; i++)
            {
                double gap = Gap(times, () =>
                {
                    using var borderless = new Stimulus($"--mode borderless --resolution {size} --seconds 30");
                    borderless.BringToFront();
                    Thread.Sleep(700);
                });
                output.WriteLine($"borderless {size}: {gap:0.0} ms");
                maxGapSameModeMs = Math.Max(maxGapSameModeMs, gap);
            }
            using var exclusive = new Stimulus($"--mode exclusive --resolution {size} --seconds 90");
            Thread.Sleep(500);
            for (int i = 0; i < 5; i++)
                foreach (string command in new[] { "enter", "leave" })
                {
                    double gap = Gap(times, () => { Assert.EndsWith("ok", exclusive.Command(command)); Thread.Sleep(1000); });
                    output.WriteLine($"exclusive {size} {command}: {gap:0.0} ms");
                    if (size == "2560x1440") maxGapSameModeMs = Math.Max(maxGapSameModeMs, gap);
                    else maxGapModeChangeMs = Math.Max(maxGapModeChangeMs, gap);
                }
        }
        output.WriteLine($"same mode {maxGapSameModeMs:0.0} ms, mode change {maxGapModeChangeMs:0.0} ms, sessions {capture.SessionsStarted}");
        Assert.True(maxGapSameModeMs <= 100, $"same-mode gap {maxGapSameModeMs} ms");
        Assert.True(maxGapModeChangeMs <= 500, $"mode-change gap {maxGapModeChangeMs} ms");
        Assert.Equal(1, capture.SessionsStarted);
    }

    [Fact]
    public void RecordsPlayableVideo()
    {
        using var stimulus = new Stimulus("--position 60,60 --seconds 30");
        using var device = Gpu.CreateDevice();
        using var capture = new ScreenCapture(device);
        capture.Start();
        Thread.Sleep(500);
        var size = capture.SourceSize;
        using var scaler = new FrameScaler(device, size);
        var packets = new List<EncodedPacket>();
        byte[] header;
        using (var encoder = new H264Encoder(device, size, 60, 30))
        {
            encoder.PacketReady += packets.Add;
            long start = Clock.Now;
            for (int i = 0; i < 600; i++)
            {
                long due = start + i * 10_000_000L / 60;
                while (Clock.Now < due) Thread.Sleep(1);
                Assert.True(capture.UseLatest((texture, source) => encoder.Encode(scaler.Convert(texture, source), due - start), out _));
            }
            encoder.Drain();
            header = encoder.SequenceHeader;
        }
        string file = TestTools.TempFile("screen.mp4");
        Mp4Writer.Write(file, new ReplaySnapshot(packets, [], packets[0].Pts, packets[^1].Pts), new VideoFormat(size, 60, header), []);
        Assert.Equal("h264", TestTools.Probe(file, "v", "codec_name"));
        Assert.Equal("2560,1440", TestTools.Probe(file, "v", "width,height"));
        Assert.InRange(int.Parse(TestTools.Probe(file, "v", "nb_frames")), 594, 606);
        File.Delete(file);
    }

    static List<long> Record(ScreenCapture capture)
    {
        var times = new List<long>();
        capture.FrameArrived += t => { lock (times) times.Add(t); };
        return times;
    }

    static double Gap(List<long> times, Action action)
    {
        long from = Clock.Now;
        action();
        // A capture that stopped completely has no closing frame, so the end of the window counts as one.
        long to = Clock.Now;
        long[] all; lock (times) all = [.. times, to];
        return TestTools.MaxGapMs(all, from, to);
    }
}
