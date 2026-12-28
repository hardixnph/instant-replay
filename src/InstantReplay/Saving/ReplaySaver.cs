using InstantReplay.Buffer;

namespace InstantReplay.Saving;

/// <summary>Writes replays one after another in the background. Only finished files get their real name.</summary>
sealed class ReplaySaver
{
    readonly SemaphoreSlim oneAtATime = new(1);

    public async Task<string> SaveAsync(ReplaySnapshot snapshot, VideoFormat format, byte[] audioConfig, string root, string app, DateTime at)
    {
        await oneAtATime.WaitAsync().ConfigureAwait(false);
        try { return await Task.Run(() => Save(snapshot, format, audioConfig, root, app, at)).ConfigureAwait(false); }
        finally { oneAtATime.Release(); }
    }

    static string Save(ReplaySnapshot snapshot, VideoFormat format, byte[] audioConfig, string root, string app, DateTime at)
    {
        string folder = Path.Combine(root, app);
        Directory.CreateDirectory(folder);
        string name = $"Replay_{at:yyyy-MM-dd_HH-mm-ss}";
        string file = Path.Combine(folder, name + ".mp4");
        for (int i = 2; File.Exists(file); i++) file = Path.Combine(folder, $"{name}_{i}.mp4");
        string partial = Path.ChangeExtension(file, ".partial.mp4");
        try
        {
            Mp4Writer.Write(partial, snapshot, format, audioConfig);
            File.Move(partial, file);
            return file;
        }
        catch
        {
            try { File.Delete(partial); } catch (IOException) { }
            throw;
        }
    }
}
