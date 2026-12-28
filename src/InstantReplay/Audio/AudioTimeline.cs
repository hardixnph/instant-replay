using System.Runtime.InteropServices;

namespace InstantReplay.Audio;

/// <summary>
/// Turns captured sound, which stops arriving when the PC is silent, into an unbroken 48 kHz stereo
/// stream of 1024-frame blocks, with silence where nothing played.
/// </summary>
sealed class AudioTimeline(long start)
{
    public const int Rate = 48000, BlockFrames = 1024;
    const int Tolerance = Rate / 50; // 20 ms: smaller offsets are timing jitter, not gaps
    const long Holdback = Clock.Second / 5;

    readonly Lock gate = new();
    readonly List<short> waiting = [];
    long emitted; // frames already sent

    /// <summary>One block of samples and its time.</summary>
    public event Action<short[], long>? Block;

    long Written => emitted + waiting.Count / 2;

    public void Write(long pts, ReadOnlySpan<short> stereo)
    {
        lock (gate)
        {
            long offset = ToFrames(pts) - Written;
            if (offset >= Tolerance) FillTo(ToFrames(pts));
            else if (offset <= -Tolerance) stereo = stereo[(int)Math.Min(stereo.Length, -offset * 2)..];
            waiting.AddRange(stereo);
        }
    }

    /// <summary>Sends every block older than a short holdback, which leaves late sound time to arrive.</summary>
    public void Advance(long now)
    {
        lock (gate)
        {
            long due = ToFrames(now - Holdback);
            if (Written < due) FillTo(due);
            int blocks = (int)(Math.Min(waiting.Count / 2, Math.Max(0, due - emitted)) / BlockFrames);
            var samples = CollectionsMarshal.AsSpan(waiting);
            for (int i = 0; i < blocks; i++)
            {
                var block = samples.Slice(i * BlockFrames * 2, BlockFrames * 2).ToArray();
                Block?.Invoke(block, start + emitted * Clock.Second / Rate);
                emitted += BlockFrames;
            }
            waiting.RemoveRange(0, blocks * BlockFrames * 2);
        }
    }

    void FillTo(long frame) => CollectionsMarshal.SetCount(waiting, (int)(frame - emitted) * 2);

    long ToFrames(long time) => (long)Math.Round((time - start) * (double)Rate / Clock.Second);
}
