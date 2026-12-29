using System.Runtime.InteropServices;
using InstantReplay.Buffer;
using SharpGen.Runtime;
using Vortice.Direct3D11;
using Vortice.MediaFoundation;

namespace InstantReplay.Encoding;

/// <summary>The graphics chip's H.264 encoder. Encode never waits; packets arrive on the encoder's own thread.</summary>
sealed class H264Encoder : IDisposable
{
    const int MaxPending = 10; // rides out about 170 ms of a busy graphics chip
    const int TransformNeedInput = 601, TransformHaveOutput = 602, TransformDrainComplete = 603;
    static readonly Result StreamChange = new(unchecked((int)0xC00D6D61));

    readonly Lock gate = new();
    readonly Queue<IMFSample> pending = new();
    readonly IMFDXGIDeviceManager manager;
    readonly IMFActivate activate;
    readonly IMFTransform transform;
    readonly IMFMediaEventGenerator events;
    readonly Thread thread;
    readonly ManualResetEventSlim drained = new();
    readonly long frameDuration;
    int inputsWanted;
    bool draining, drainSent, disposed;
    byte[] space = [];

    public H264Encoder(ID3D11Device device, Size size, int fps, int bitrateMbps)
    {
        MediaFoundation.EnsureStarted();
        frameDuration = Clock.Second / fps;
        manager = MediaFactory.MFCreateDXGIDeviceManager();
        manager.ResetDevice(device).CheckError();
        (activate, transform) = Open();
        events = transform.QueryInterface<IMFMediaEventGenerator>();

        using (var output = MediaFoundation.VideoType(size, fps))
        {
            output.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.H264);
            output.Set(MediaTypeAttributeKeys.AvgBitrate, (uint)bitrateMbps * 1_000_000u);
            output.Set(MediaTypeAttributeKeys.Mpeg2Profile, 100u); // High
            using var codec = new CodecApi(transform);
            codec.Set(CodecApi.RateControlMode, 0u); // CBR
            codec.Set(CodecApi.MeanBitRate, (uint)bitrateMbps * 1_000_000u);
            codec.Set(CodecApi.GopSize, (uint)fps);
            codec.Set(CodecApi.BPictureCount, 0u);
            codec.Set(CodecApi.LowLatency, true);
            transform.SetOutputType(0, output, 0);
        }
        using (var input = MediaFoundation.VideoType(size, fps))
        {
            input.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.NV12);
            transform.SetInputType(0, input, 0);
        }
        transform.ProcessMessage(TMessageType.MessageNotifyBeginStreaming, 0);
        transform.ProcessMessage(TMessageType.MessageNotifyStartOfStream, 0);
        thread = new Thread(EventLoop) { IsBackground = true, Name = "H264 encoder", Priority = ThreadPriority.AboveNormal };
        thread.Start();
    }

    public event Action<EncodedPacket>? PacketReady;

    /// <summary>Raised once if the encoder stops working, for example when the graphics driver resets.</summary>
    public event Action<Exception>? Faulted;

    public long SkippedFrames { get; private set; }

    /// <summary>SPS and PPS, known once the first packet is out.</summary>
    public byte[] SequenceHeader { get; private set; } = [];

    public void Encode(ID3D11Texture2D nv12, long pts)
    {
        lock (gate)
        {
            if (disposed || draining) return;
            if (pending.Count >= MaxPending) { SkippedFrames++; return; }
            using var buffer = MediaFactory.MFCreateDXGISurfaceBuffer(typeof(ID3D11Texture2D).GUID, nv12, 0, false);
            using (var buffer2D = buffer.QueryInterface<IMF2DBuffer>()) buffer.CurrentLength = buffer2D.ContiguousLength;
            var sample = MediaFactory.MFCreateSample();
            sample.AddBuffer(buffer);
            sample.SampleTime = pts;
            sample.SampleDuration = frameDuration;
            pending.Enqueue(sample);
            Feed();
        }
    }

    /// <summary>Finishes everything already given to the encoder. Nothing can be encoded afterwards.</summary>
    public void Drain()
    {
        lock (gate) { draining = true; Feed(); }
        drained.Wait(3000);
    }

    void Feed()
    {
        while (inputsWanted > 0 && pending.TryDequeue(out var sample))
        {
            inputsWanted--;
            using (sample) transform.ProcessInput(0, sample, 0);
        }
        if (draining && !drainSent && pending.Count == 0)
        {
            drainSent = true;
            transform.ProcessMessage(TMessageType.MessageNotifyEndOfStream, 0);
            transform.ProcessMessage(TMessageType.MessageCommandDrain, 0);
        }
    }

    void EventLoop()
    {
        try
        {
            while (true)
            {
                using var e = events.GetEvent(0);
                e.Status.CheckError();
                switch ((int)e.EventType)
                {
                    case TransformNeedInput:
                        lock (gate) { inputsWanted++; Feed(); }
                        break;
                    case TransformHaveOutput:
                        ReadOutput();
                        break;
                    case TransformDrainComplete:
                        return;
                }
            }
        }
        catch (Exception e)
        {
            bool report;
            lock (gate) report = !disposed && !drainSent;
            if (report) Faulted?.Invoke(e);
        }
        finally { drained.Set(); }
    }

    void ReadOutput()
    {
        var output = new OutputDataBuffer();
        var result = transform.ProcessOutput(ProcessOutputFlags.None, 1, ref output, out _);
        output.Events?.Dispose();
        if (result == StreamChange)
        {
            using var type = transform.GetOutputAvailableType(0, 0);
            transform.SetOutputType(0, type, 0);
            return;
        }
        result.CheckError();
        using var sample = output.Sample;
        var packet = MediaFoundation.ToPacket(sample, ref space);
        if (SequenceHeader.Length == 0) SequenceHeader = AnnexB.ParameterSets(packet.Data.Span);
        PacketReady?.Invoke(packet);
    }

    (IMFActivate, IMFTransform) Open()
    {
        const uint hardwareSorted = 0x04 | 0x40;
        var wanted = new RegisterTypeInfo { GuidMajorType = MediaTypeGuids.Video, GuidSubtype = VideoFormatGuids.H264 };
        using var found = MediaFactory.MFTEnumEx(TransformCategoryGuids.VideoEncoder, hardwareSorted, null, wanted);
        foreach (var candidate in found)
        {
            try
            {
                var mft = candidate.ActivateObject<IMFTransform>();
                using (var attributes = mft.Attributes)
                    attributes.Set(TransformAttributeKeys.TransformAsyncUnlock, 1u);
                mft.ProcessMessage(TMessageType.MessageSetD3DManager, (nuint)(nint)manager.NativePointer);
                candidate.AddRef(); // the collection releases its own reference
                return (new IMFActivate(candidate.NativePointer), mft);
            }
            catch (SharpGenException e) { Log.Error("a hardware encoder could not be used", e); }
        }
        throw new NotSupportedException("No hardware H.264 encoder was found on this graphics card.");
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            draining = true;
            while (pending.TryDequeue(out var sample)) sample.Dispose();
            try { Feed(); } catch (SharpGenException) { }
            disposed = true;
        }
        // GetEvent only returns when the drain finishes or the transform is shut down.
        if (!thread.Join(1000)) { activate.ShutdownObject(); thread.Join(2000); }
        else activate.ShutdownObject();
        events.Dispose();
        transform.Dispose();
        activate.Dispose();
        manager.Dispose();
        drained.Dispose();
    }
}

static class AnnexB
{
    /// <summary>The SPS and PPS units, start codes included, that open a keyframe.</summary>
    public static byte[] ParameterSets(ReadOnlySpan<byte> data)
    {
        var result = new List<byte>();
        int start = NextStart(data, 0);
        while (start < data.Length)
        {
            int next = NextStart(data, start + 3);
            int type = data[start + 3] & 0x1F;
            if (type is 7 or 8) { result.Add(0); result.AddRange(data[start..next].TrimEnd((byte)0)); }
            if (type is 1 or 5) break;
            start = next;
        }
        return [.. result];
    }

    static int NextStart(ReadOnlySpan<byte> data, int from)
    {
        for (int i = from; i + 3 < data.Length; i++)
            if (data[i] == 0 && data[i + 1] == 0 && data[i + 2] == 1) return i;
        return data.Length;
    }
}

/// <summary>The part of ICodecAPI needed to configure an encoder, which the library does not wrap.</summary>
sealed unsafe class CodecApi : IDisposable
{
    public static readonly Guid RateControlMode = new("1c0608e9-370c-4710-8a58-cb6181c42423");
    public static readonly Guid MeanBitRate = new("f7222374-2144-4815-b550-a37f8e12ee52");
    public static readonly Guid GopSize = new("95f31b26-95a4-41aa-9303-246a7fc6eef1");
    public static readonly Guid BPictureCount = new("8d390aac-dc5c-4200-b57f-814d04babab2");
    public static readonly Guid LowLatency = new("9c27891a-ed7a-40e1-88e8-b22727a024ee");

    readonly IntPtr api;

    public CodecApi(IMFTransform transform)
    {
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(transform.NativePointer, new Guid("901db4c7-31ce-41a2-85dc-8fa0bf41b8da"), out api));
    }

    public void Set(Guid key, uint value) => Set(key, 19 /* VT_UI4 */, value);

    public void Set(Guid key, bool value) => Set(key, 11 /* VT_BOOL */, value ? 0xFFFFu : 0u);

    void Set(Guid key, ushort type, uint value)
    {
        var variant = stackalloc ulong[3];
        variant[0] = type; variant[1] = value; variant[2] = 0;
        var setValue = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, ulong*, int>)(*(void***)api)[9];
        int hr = setValue(api, &key, variant);
        if (hr < 0) Log.Info($"encoder setting {key} was refused ({hr:x})");
    }

    public void Dispose() => Marshal.Release(api);
}
