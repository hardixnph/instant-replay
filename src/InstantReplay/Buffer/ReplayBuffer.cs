namespace InstantReplay.Buffer;

record ReplaySnapshot(IReadOnlyList<EncodedPacket> Video, IReadOnlyList<EncodedPacket> Audio, long Start, long End);

/// <summary>The last few minutes of encoded video and audio, in memory.</summary>
sealed class ReplayBuffer(TimeSpan length)
{
    // A save waits a moment for the encoder, so the start of its window must still be here by then.
    const long SaveMargin = 6 * Clock.Second / 10;

    readonly Lock gate = new();
    readonly LinkedList<List<EncodedPacket>> groups = new(); // each starts with a keyframe
    readonly Queue<EncodedPacket> audio = new();
    TimeSpan length = length;
    long bytes, newestVideo = long.MinValue, newestAudio = long.MinValue;

    public TimeSpan Length
    {
        get { lock (gate) return length; }
        set { lock (gate) { length = value; Evict(); } }
    }

    public long Bytes { get { lock (gate) return bytes; } }

    /// <summary>True once both picture and sound have arrived up to <paramref name="time"/>.</summary>
    public bool HasReached(long time)
    {
        lock (gate) return newestVideo >= time && newestAudio >= time;
    }

    public void AddVideo(EncodedPacket packet)
    {
        lock (gate)
        {
            if (packet.IsKey) groups.AddLast([]);
            if (groups.Last == null) return;
            groups.Last.Value.Add(packet);
            bytes += packet.Data.Length;
            newestVideo = Math.Max(newestVideo, packet.Pts + packet.Duration);
            Evict();
        }
    }

    public void AddAudio(EncodedPacket packet)
    {
        lock (gate)
        {
            audio.Enqueue(packet);
            bytes += packet.Data.Length;
            newestAudio = Math.Max(newestAudio, packet.Pts + packet.Duration);
            Evict();
        }
    }

    public void Clear()
    {
        lock (gate)
        {
            groups.Clear();
            audio.Clear();
            bytes = 0;
            newestVideo = newestAudio = long.MinValue;
        }
    }

    /// <summary>The footage of the last <see cref="Length"/> before <paramref name="end"/>, or null when there is none.</summary>
    public ReplaySnapshot? Snapshot(long end)
    {
        lock (gate)
        {
            long wanted = end - length.Ticks;
            var node = groups.First;
            while (node?.Next != null && node.Next.Value[0].Pts <= wanted) node = node.Next;
            var video = new List<EncodedPacket>();
            for (; node != null; node = node.Next)
                foreach (var packet in node.Value)
                    if (packet.Pts <= end) video.Add(packet);
            if (video.Count == 0) return null;
            long start = video[0].Pts, stop = Math.Min(end, video[^1].Pts + video[^1].Duration);
            return new ReplaySnapshot(video, [.. audio.Where(a => a.Pts >= start && a.Pts < stop)], start, stop);
        }
    }

    void Evict()
    {
        long newest = Math.Max(newestVideo, newestAudio);
        if (newest == long.MinValue) return;
        long oldest = newest - length.Ticks - SaveMargin;
        while (groups.First?.Next != null && groups.First.Next.Value[0].Pts <= oldest)
        {
            foreach (var packet in groups.First.Value) bytes -= packet.Data.Length;
            groups.RemoveFirst();
        }
        long keepAudioFrom = groups.First != null ? Math.Min(groups.First.Value[0].Pts, oldest) : oldest;
        while (audio.TryPeek(out var first) && first.Pts + first.Duration < keepAudioFrom)
            bytes -= audio.Dequeue().Data.Length;
    }
}
