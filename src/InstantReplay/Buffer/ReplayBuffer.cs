namespace InstantReplay.Buffer;

/// <summary>Footage to save. Its files stay until it is disposed, whatever happens to the buffer.</summary>
sealed record ReplaySnapshot(IReadOnlyList<StoredPacket> Video, IReadOnlyList<StoredPacket> Audio, long Start, long End) : IDisposable
{
    PacketFile[]? files;

    public static ReplaySnapshot Create(List<StoredPacket> video, List<StoredPacket> audio, long start, long end)
    {
        PacketFile[] files = [.. video.Concat(audio).Select(p => p.File).Distinct()];
        foreach (var file in files) file.Use();
        return new ReplaySnapshot(video, audio, start, end) { files = files };
    }

    public void Dispose()
    {
        foreach (var file in Interlocked.Exchange(ref files, null) ?? []) file.Release();
    }
}

/// <summary>
/// The last few minutes of encoded video and audio. The data is in temporary files, because at high quality it is
/// gigabytes; only the index is in memory.
/// </summary>
sealed class ReplayBuffer : IDisposable
{
    // A save waits a moment for the encoder, so the start of its window must still be here by then.
    const long SaveMargin = 6 * Clock.Second / 10;

    readonly Lock gate = new();
    readonly string folder;
    readonly int fileSize;
    readonly LinkedList<List<StoredPacket>> groups = new(); // each starts with a keyframe
    readonly Queue<StoredPacket> audio = new();
    PacketFile? current;
    TimeSpan length;
    bool told, needKeyframe = true;
    long bytes, newestVideo = long.MinValue, newestAudio = long.MinValue;

    public ReplayBuffer(TimeSpan length, string folder, int fileSize = 32 << 20)
    {
        (this.length, this.folder, this.fileSize) = (length, folder, fileSize);
        PacketFile.RemoveLeftovers(folder);
    }

    /// <summary>Raised when footage cannot be written, for example because the drive is full; once until the buffer is cleared.</summary>
    public event Action<string>? Problem;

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
        string? problem;
        lock (gate)
        {
            // Nothing after a missing frame can be decoded until the next keyframe.
            if (needKeyframe && !packet.IsKey) return;
            var stored = Store(packet, out problem);
            needKeyframe = stored == null;
            if (stored != null)
            {
                if (packet.IsKey) groups.AddLast([]);
                groups.Last!.Value.Add(stored);
                newestVideo = Math.Max(newestVideo, packet.Pts + packet.Duration);
                Evict();
            }
        }
        if (problem != null) Problem?.Invoke(problem);
    }

    public void AddAudio(EncodedPacket packet)
    {
        string? problem;
        lock (gate)
        {
            if (Store(packet, out problem) is { } stored)
            {
                audio.Enqueue(stored);
                newestAudio = Math.Max(newestAudio, packet.Pts + packet.Duration);
                Evict();
            }
        }
        if (problem != null) Problem?.Invoke(problem);
    }

    public void Clear()
    {
        lock (gate)
        {
            foreach (var group in groups) foreach (var packet in group) Drop(packet);
            foreach (var packet in audio) Drop(packet);
            groups.Clear();
            audio.Clear();
            current?.Release();
            current = null;
            needKeyframe = true;
            told = false;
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
            var video = new List<StoredPacket>();
            for (; node != null; node = node.Next)
                foreach (var packet in node.Value)
                    if (packet.Pts <= end) video.Add(packet);
            if (video.Count == 0) return null;
            long start = video[0].Pts, stop = Math.Min(end, video[^1].Pts + video[^1].Duration);
            return ReplaySnapshot.Create(video, [.. audio.Where(a => a.Pts >= start && a.Pts < stop)], start, stop);
        }
    }

    StoredPacket? Store(EncodedPacket packet, out string? problem)
    {
        problem = null;
        try
        {
            if (current != null && current.Size > 0 && current.Size + packet.Data.Length > fileSize)
            {
                current.Release();
                current = null;
            }
            current ??= new PacketFile(folder);
            long offset = current.Append(packet.Data.Span);
            current.Use();
            bytes += packet.Data.Length;
            return new StoredPacket(current, offset, packet.Data.Length, packet.Pts, packet.Duration, packet.IsKey);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (!told) problem = e.Message;
            told = true;
            return null;
        }
    }

    void Drop(StoredPacket packet)
    {
        bytes -= packet.Length;
        packet.File.Release();
    }

    void Evict()
    {
        long newest = Math.Max(newestVideo, newestAudio);
        if (newest == long.MinValue) return;
        long oldest = newest - length.Ticks - SaveMargin;
        while (groups.First?.Next != null && groups.First.Next.Value[0].Pts <= oldest)
        {
            foreach (var packet in groups.First.Value) Drop(packet);
            groups.RemoveFirst();
        }
        long keepAudioFrom = groups.First != null ? Math.Min(groups.First.Value[0].Pts, oldest) : oldest;
        while (audio.TryPeek(out var first) && first.Pts + first.Duration < keepAudioFrom) Drop(audio.Dequeue());
    }

    public void Dispose() => Clear();
}
