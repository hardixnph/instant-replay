using System.Runtime.InteropServices;
using InstantReplay.Audio;
using InstantReplay.Buffer;
using SharpGen.Runtime;
using Vortice.MediaFoundation;

namespace InstantReplay.Encoding;

/// <summary>Windows' AAC encoder at 192 kbps. Packets are raised on the calling thread.</summary>
sealed class AacEncoder : IDisposable
{
    const uint BytesPerSecond = 192_000 / 8;
    static readonly Result NeedMoreInput = new(unchecked((int)0xC00D6D72));

    readonly IMFTransform transform;
    readonly int outputSize;
    byte[] space = [];

    public AacEncoder()
    {
        MediaFoundation.EnsureStarted();
        const uint syncSorted = 0x01 | 0x40;
        var wanted = new RegisterTypeInfo { GuidMajorType = MediaTypeGuids.Audio, GuidSubtype = AudioFormatGuids.Aac };
        using (var found = MediaFactory.MFTEnumEx(TransformCategoryGuids.AudioEncoder, syncSorted, null, wanted))
            transform = found.First().ActivateObject<IMFTransform>();
        using (var input = AudioType(AudioFormatGuids.Pcm))
        {
            input.Set(MediaTypeAttributeKeys.AudioBlockAlignment, 4u);
            input.Set(MediaTypeAttributeKeys.AudioAvgBytesPerSecond, (uint)AudioTimeline.Rate * 4);
            transform.SetInputType(0, input, 0);
        }
        using (var output = AudioType(AudioFormatGuids.Aac))
        {
            output.Set(MediaTypeAttributeKeys.AudioAvgBytesPerSecond, BytesPerSecond);
            transform.SetOutputType(0, output, 0);
        }
        using (var current = transform.GetOutputCurrentType(0))
            AudioConfig = current.GetBlob(MediaTypeAttributeKeys.UserData);
        outputSize = Math.Max(transform.GetOutputStreamInfo(0).Size, 8192);
        transform.ProcessMessage(TMessageType.MessageNotifyBeginStreaming, 0);
        transform.ProcessMessage(TMessageType.MessageNotifyStartOfStream, 0);
    }

    public event Action<EncodedPacket>? PacketReady;

    /// <summary>The AAC header data an MP4 needs.</summary>
    public byte[] AudioConfig { get; }

    /// <summary>The compressed format, as the MP4 writer needs it.</summary>
    public static IMFMediaType CompressedType(byte[] audioConfig)
    {
        var type = AudioType(AudioFormatGuids.Aac);
        type.Set(MediaTypeAttributeKeys.AudioAvgBytesPerSecond, BytesPerSecond);
        type.SetBlob(MediaTypeAttributeKeys.UserData, audioConfig);
        return type;
    }

    public void Encode(short[] block, long pts)
    {
        using (var sample = MediaFoundation.ToSample(MemoryMarshal.AsBytes<short>(block), pts, block.Length / 2 * Clock.Second / AudioTimeline.Rate))
            transform.ProcessInput(0, sample, 0);
        while (true)
        {
            using var buffer = MediaFactory.MFCreateMemoryBuffer(outputSize);
            using var sample = MediaFactory.MFCreateSample();
            sample.AddBuffer(buffer);
            var output = new OutputDataBuffer { Sample = sample };
            var result = transform.ProcessOutput(ProcessOutputFlags.None, 1, ref output, out _);
            output.Events?.Dispose();
            if (result == NeedMoreInput) return;
            result.CheckError();
            PacketReady?.Invoke(MediaFoundation.ToPacket(sample, ref space) with { IsKey = true });
        }
    }

    static IMFMediaType AudioType(Guid subtype)
    {
        var type = MediaFactory.MFCreateMediaType();
        type.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Audio);
        type.Set(MediaTypeAttributeKeys.Subtype, subtype);
        type.Set(MediaTypeAttributeKeys.AudioSamplesPerSecond, (uint)AudioTimeline.Rate);
        type.Set(MediaTypeAttributeKeys.AudioNumChannels, 2u);
        type.Set(MediaTypeAttributeKeys.AudioBitsPerSample, 16u);
        return type;
    }

    public void Dispose() => transform.Dispose();
}
