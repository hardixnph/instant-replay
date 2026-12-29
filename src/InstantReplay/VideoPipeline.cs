using InstantReplay.Buffer;
using InstantReplay.Capture;
using InstantReplay.Encoding;
using Vortice.Direct3D11;

namespace InstantReplay;

/// <summary>Screen to encoded packets at a steady frame rate. A still screen or a capture hiccup repeats the last picture.</summary>
sealed class VideoPipeline : IDisposable
{
    readonly ID3D11Device device;
    readonly FrameScaler scaler;
    readonly H264Encoder encoder;
    readonly Thread thread;
    readonly int fps;
    readonly Lock pictureGate = new();
    ID3D11Texture2D? picture;
    bool pictureUsed;
    volatile bool stop;
    int reported;

    public VideoPipeline(Size size, int fps, int bitrateMbps, Action<EncodedPacket> packetReady)
    {
        this.fps = fps;
        Size = size;
        device = Gpu.CreateDevice();
        try
        {
            scaler = new FrameScaler(device, size);
            encoder = new H264Encoder(device, size, fps, bitrateMbps);
            encoder.PacketReady += packetReady;
            encoder.Faulted += Fault;
            Capture = new ScreenCapture(device, fps, OnPicture);
            Capture.Start();
        }
        catch
        {
            Capture?.Dispose(); encoder?.Dispose(); scaler?.Dispose(); device.Dispose();
            throw;
        }
        thread = new Thread(Run) { IsBackground = true, Name = "Frame clock", Priority = ThreadPriority.Highest };
        thread.Start();
    }

    /// <summary>Raised once when the graphics side is broken and this pipeline must be replaced.</summary>
    public event Action<VideoPipeline, Exception>? Faulted;

    public Size Size { get; }

    public ScreenCapture Capture { get; }

    public byte[] SequenceHeader => encoder.SequenceHeader;

    public long SkippedFrames => encoder.SkippedFrames;

    void OnPicture(ID3D11Texture2D texture, Size source)
    {
        // A picture the encoder has not been given yet is replaced, so fast screens cannot use up the scaler's textures.
        lock (pictureGate)
        {
            picture = scaler.Convert(texture, source, replaceLast: picture != null && !pictureUsed);
            pictureUsed = false;
        }
    }

    void Run()
    {
        try
        {
            using var clock = new FrameClock(fps);
            long skippedBefore = 0;
            int stuck = 0;
            while (!stop)
            {
                long time = clock.Next();
                lock (pictureGate)
                    if (picture != null)
                    {
                        encoder.Encode(picture, time);
                        pictureUsed = true;
                    }
                stuck = encoder.SkippedFrames > skippedBefore ? stuck + 1 : 0;
                skippedBefore = encoder.SkippedFrames;
                if (stuck > 2 * fps) throw new TimeoutException("The video encoder stopped responding.");
                if (device.DeviceRemovedReason.Failure) throw new InvalidOperationException($"The graphics device was reset ({device.DeviceRemovedReason}).");
            }
        }
        catch (Exception e) { Fault(e); }
    }

    void Fault(Exception e)
    {
        if (stop || Interlocked.Exchange(ref reported, 1) != 0) return;
        // Whoever handles this disposes the pipeline, which waits for the thread we may be on.
        Task.Run(() => Faulted?.Invoke(this, e));
    }

    public void Dispose()
    {
        stop = true;
        thread.Join(2000);
        Capture.Dispose();
        encoder.Dispose();
        scaler.Dispose();
        device.Dispose();
    }
}
