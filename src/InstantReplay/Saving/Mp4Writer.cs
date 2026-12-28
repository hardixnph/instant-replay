using InstantReplay.Buffer;
using InstantReplay.Encoding;
using Vortice.MediaFoundation;

namespace InstantReplay.Saving;

record VideoFormat(Size Size, int Fps, byte[] SequenceHeader);

/// <summary>Puts already encoded packets into an MP4 without encoding them again.</summary>
static class Mp4Writer
{
    public static void Write(string path, ReplaySnapshot snapshot, VideoFormat format, byte[] audioConfig)
    {
        MediaFoundation.EnsureStarted();
        using var attributes = MediaFactory.MFCreateAttributes(2);
        attributes.Set(TranscodeAttributeKeys.TranscodeContainertype, TranscodeContainerTypeGuids.Mpeg4);
        attributes.Set(SinkWriterAttributeKeys.DisableThrottling, 1u);
        using var writer = MediaFactory.MFCreateSinkWriterFromURL(path, null, attributes);

        using var videoType = MediaFoundation.VideoType(format.Size, format.Fps);
        videoType.Set(MediaTypeAttributeKeys.Subtype, VideoFormatGuids.H264);
        videoType.SetBlob(MediaTypeAttributeKeys.MpegSequenceHeader, format.SequenceHeader);
        int video = writer.AddStream(videoType);
        writer.SetInputMediaType(video, videoType, null);
        int audio = -1;
        if (snapshot.Audio.Count > 0)
        {
            if (audioConfig.Length == 0) throw new ArgumentException("There is sound but no sound format.", nameof(audioConfig));
            using var audioType = AacEncoder.CompressedType(audioConfig);
            audio = writer.AddStream(audioType);
            writer.SetInputMediaType(audio, audioType, null);
        }
        writer.BeginWriting();

        // Both streams in time order, so the file plays back without seeking.
        int a = 0;
        foreach (var packet in snapshot.Video)
        {
            while (a < snapshot.Audio.Count && snapshot.Audio[a].Pts <= packet.Pts) WritePacket(audio, snapshot.Audio[a++]);
            WritePacket(video, packet);
        }
        while (a < snapshot.Audio.Count) WritePacket(audio, snapshot.Audio[a++]);
        writer.Finalize();

        void WritePacket(int stream, EncodedPacket packet)
        {
            using var sample = MediaFoundation.ToSample(packet.Data, packet.Pts - snapshot.Start, packet.Duration);
            sample.Set(SampleAttributeKeys.CleanPoint, packet.IsKey ? 1u : 0u);
            writer.WriteSample(stream, sample);
        }
    }
}
