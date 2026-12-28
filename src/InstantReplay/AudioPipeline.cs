using InstantReplay.Audio;
using InstantReplay.Buffer;
using InstantReplay.Encoding;

namespace InstantReplay;

/// <summary>PC sound to encoded packets, on its own thread so nothing on the video side can interrupt it.</summary>
sealed class AudioPipeline : IDisposable
{
    readonly LoopbackSource source = new();
    readonly AudioTimeline timeline = new(Clock.Now);
    readonly AacEncoder encoder = new();
    readonly Thread thread;
    volatile bool stop;

    public AudioPipeline(Action<EncodedPacket> packetReady)
    {
        encoder.PacketReady += packetReady;
        timeline.Block += encoder.Encode;
        source.Samples += (time, samples) => timeline.Write(time, samples);
        source.Start();
        thread = new Thread(Run) { IsBackground = true, Name = "Audio encoder", Priority = ThreadPriority.AboveNormal };
        thread.Start();
    }

    public byte[] AudioConfig => encoder.AudioConfig;

    void Run()
    {
        while (!stop)
        {
            try { timeline.Advance(Clock.Now); }
            catch (Exception e) { Log.Error("sound could not be encoded", e); Thread.Sleep(1000); }
            Thread.Sleep(20);
        }
    }

    public void Dispose()
    {
        stop = true;
        source.Dispose();
        thread.Join(2000);
        encoder.Dispose();
    }
}
