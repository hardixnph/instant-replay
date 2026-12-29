using System.Runtime.InteropServices;
using InstantReplay.Buffer;
using Vortice.MediaFoundation;

namespace InstantReplay.Encoding;

static class MediaFoundation
{
    static readonly Lazy<bool> started = new(() => { MediaFactory.MFStartup(false).CheckError(); return true; });

    public static void EnsureStarted() => _ = started.Value;

    public static ulong Pack(int high, int low) => (ulong)(uint)high << 32 | (uint)low;

    public static unsafe IMFSample ToSample(ReadOnlySpan<byte> data, long time, long duration)
    {
        using var buffer = MediaFactory.MFCreateMemoryBuffer(data.Length);
        buffer.Lock(out IntPtr p, out _, out _);
        data.CopyTo(new Span<byte>((void*)p, data.Length));
        buffer.Unlock();
        buffer.CurrentLength = data.Length;
        var sample = MediaFactory.MFCreateSample();
        sample.AddBuffer(buffer);
        sample.SampleTime = time;
        sample.SampleDuration = duration;
        return sample;
    }

    /// <param name="space">Reused for every packet, because at high quality new ones would pile up in memory.</param>
    public static EncodedPacket ToPacket(IMFSample sample, ref byte[] space)
    {
        using var buffer = sample.ConvertToContiguousBuffer();
        buffer.Lock(out IntPtr p, out _, out int length);
        if (space.Length < length) space = new byte[length * 3 / 2];
        Marshal.Copy(p, space, 0, length);
        buffer.Unlock();
        bool key = sample.GetUInt32(SampleAttributeKeys.CleanPoint, out uint clean).Success && clean != 0;
        return new EncodedPacket(space.AsMemory(0, length), sample.SampleTime, sample.SampleDuration, key);
    }

    public static IMFMediaType VideoType(Size size, int fps)
    {
        EnsureStarted();
        var type = MediaFactory.MFCreateMediaType();
        type.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
        type.Set(MediaTypeAttributeKeys.FrameSize, Pack(size.Width, size.Height));
        type.Set(MediaTypeAttributeKeys.FrameRate, Pack(fps, 1));
        type.Set(MediaTypeAttributeKeys.PixelAspectRatio, Pack(1, 1));
        type.Set(MediaTypeAttributeKeys.InterlaceMode, 2u); // progressive
        type.Set(MediaTypeAttributeKeys.VideoPrimaries, 2u); // BT.709, for all four
        type.Set(MediaTypeAttributeKeys.TransferFunction, 5u);
        type.Set(MediaTypeAttributeKeys.YuvMatrix, 1u);
        type.Set(MediaTypeAttributeKeys.VideoNominalRange, 2u); // 16-235
        return type;
    }
}
