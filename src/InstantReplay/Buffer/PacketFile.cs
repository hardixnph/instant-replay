using Microsoft.Win32.SafeHandles;

namespace InstantReplay.Buffer;

/// <summary>
/// One temporary file of packets. It is counted by its users and gone when the last one releases it.
/// Windows also deletes it if the app is killed.
/// </summary>
sealed class PacketFile
{
    public const string Extension = ".replaybuffer";

    readonly SafeFileHandle handle;
    int users = 1;

    public PacketFile(string folder)
    {
        Directory.CreateDirectory(folder);
        handle = File.OpenHandle(Path.Combine(folder, Guid.NewGuid().ToString("N") + Extension),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, FileOptions.DeleteOnClose);
    }

    public long Size { get; private set; }

    public long Append(ReadOnlySpan<byte> data)
    {
        long offset = Size;
        RandomAccess.Write(handle, data, offset);
        Size += data.Length;
        return offset;
    }

    public void Read(Span<byte> target, long offset)
    {
        while (target.Length > 0)
        {
            int read = RandomAccess.Read(handle, target, offset);
            if (read == 0) throw new EndOfStreamException("The replay buffer file is incomplete.");
            target = target[read..];
            offset += read;
        }
    }

    public void Use() => Interlocked.Increment(ref users);

    public void Release()
    {
        if (Interlocked.Decrement(ref users) == 0) handle.Dispose();
    }

    /// <summary>Removes files left by a power cut. Files another running copy uses cannot be deleted and stay.</summary>
    public static void RemoveLeftovers(string folder)
    {
        if (!Directory.Exists(folder)) return;
        foreach (string file in Directory.GetFiles(folder, "*" + Extension))
        {
            try { File.Delete(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}

/// <summary>Where a packet is stored, and when it plays.</summary>
sealed record StoredPacket(PacketFile File, long Offset, int Length, long Pts, long Duration, bool IsKey)
{
    /// <summary>Fills exactly <see cref="Length"/> bytes.</summary>
    public void Read(Span<byte> target) => File.Read(target[..Length], Offset);
}
