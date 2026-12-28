using InstantReplay.Audio;
using InstantReplay.Buffer;
using InstantReplay.Encoding;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace InstantReplay.Tests;

[Collection("Hardware"), Trait("Category", "Hardware")]
public class AudioHardwareTests(ITestOutputHelper output)
{
    /// <summary>A very quiet 1 kHz tone.</summary>
    sealed class Tone : IWaveProvider
    {
        int n;
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
        public int Read(byte[] buffer, int offset, int count)
        {
            var samples = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(buffer.AsSpan(offset, count));
            for (int i = 0; i + 1 < samples.Length; i += 2, n++)
                samples[i] = samples[i + 1] = 0.01f * MathF.Sin(n * 2 * MathF.PI / 48);
            return count;
        }
    }

    // Strength of 1 kHz in one block, as an amplitude, so other sounds on the PC do not count.
    static double Strength(short[] block)
    {
        double re = 0, im = 0;
        for (int i = 0; i < 960; i++)
        {
            double angle = 2 * Math.PI * i / 48;
            re += block[i * 2] * Math.Cos(angle);
            im += block[i * 2] * Math.Sin(angle);
        }
        return Math.Sqrt(re * re + im * im) * 2 / 960;
    }

    [Fact]
    public void CapturesPlayedTone()
    {
        long start = Clock.Now;
        var timeline = new AudioTimeline(start);
        var blocks = new List<(long Pts, double Strength)>();
        timeline.Block += (b, pts) => blocks.Add((pts, Strength(b)));
        using (var source = new LoopbackSource())
        {
            source.Samples += (pts, samples) => timeline.Write(pts, samples);
            source.Start();
            Thread.Sleep(500);
            using (var player = new WasapiOut(AudioClientShareMode.Shared, 50))
            {
                player.Init(new Tone());
                player.Play();
                Thread.Sleep(2000);
            }
            Thread.Sleep(300);
        }
        timeline.Advance(Clock.Now);
        for (int i = 0; i < blocks.Count; i++) Assert.Equal(start + i * 1024L * 10_000_000 / 48000, blocks[i].Pts);
        double seconds = blocks.Count(b => b.Strength > 100) * 1024 / 48000.0;
        output.WriteLine($"tone heard for {seconds:0.00} s, strongest {blocks.Max(b => b.Strength):0}");
        Assert.InRange(seconds, 1.7, 2.2);
    }

    [Fact]
    public void AacKeepsEveryBlockAndItsTime()
    {
        using var encoder = new AacEncoder();
        var packets = new List<EncodedPacket>();
        encoder.PacketReady += packets.Add;
        for (int i = 0; i < 470; i++) encoder.Encode(new short[2048], 7_000_000 + i * 1024L * 10_000_000 / 48000);
        Assert.InRange(packets.Count, 465, 470);
        for (int i = 1; i < packets.Count; i++) Assert.InRange(packets[i].Pts - packets[i - 1].Pts, 213_300, 213_400);
        Assert.InRange(packets[0].Pts, 7_000_000 - 500_000, 7_000_000 + 500_000);
        Assert.NotEmpty(encoder.AudioConfig);
    }
}
