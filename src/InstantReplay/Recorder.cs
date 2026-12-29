using System.Runtime.InteropServices;
using InstantReplay.Buffer;
using InstantReplay.Config;
using InstantReplay.Saving;

namespace InstantReplay;

enum RecorderState { Recording, Paused, Failed }

/// <summary>Keeps the replay buffer filled and saves it. Sound, video and saving fail and recover independently.</summary>
sealed class Recorder(Settings settings) : IDisposable
{
    readonly Lock gate = new();
    readonly ReplayBuffer buffer = new(TimeSpan.FromMinutes(settings.Minutes), BufferFolder);
    readonly ReplaySaver saver = new();
    static readonly string BufferFolder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InstantReplay", "buffer");

    Settings settings = settings;
    AudioPipeline? audio;
    VideoPipeline? video;
    byte[] sequenceHeader = [];
    Size size;
    bool disposed;

    /// <summary>The new state, and a message when there is something to tell.</summary>
    public event Action<RecorderState, string?>? StateChanged;

    public RecorderState State { get; private set; } = RecorderState.Paused;

    public long SkippedFrames => video?.SkippedFrames ?? 0;

    internal VideoPipeline? Video => video;

    /// <summary>Starts with an empty buffer.</summary>
    public void Start()
    {
        string? problem = null;
        lock (gate)
        {
            if (disposed) return;
            StopPipelines();
            buffer.Clear();
            buffer.Problem -= OnBufferProblem;
            buffer.Problem += OnBufferProblem;
            size = MainMonitorSize();
            try
            {
                audio = new AudioPipeline(buffer.AddAudio);
                video = CreateVideo();
                State = RecorderState.Recording;
            }
            catch (Exception e)
            {
                Log.Error("recording could not start", e);
                StopPipelines();
                State = RecorderState.Failed;
                problem = e.Message;
            }
        }
        if (problem == null) Log.Info($"recording {size.Width}x{size.Height} at {settings.Fps} fps, {settings.BitrateMbps} Mbps, last {settings.Minutes} min");
        StateChanged?.Invoke(State, problem);
    }

    public void Pause()
    {
        lock (gate)
        {
            StopPipelines();
            buffer.Clear();
            State = RecorderState.Paused;
        }
        Log.Info("replay off");
        StateChanged?.Invoke(State, null);
    }

    /// <summary>A new length keeps the footage. One MP4 cannot mix frame rates or qualities, so those start again.</summary>
    public void Apply(Settings next)
    {
        bool restart;
        lock (gate)
        {
            restart = State != RecorderState.Paused && (next.Fps != settings.Fps || next.BitrateMbps != settings.BitrateMbps);
            settings = next;
            buffer.Length = TimeSpan.FromMinutes(next.Minutes);
        }
        if (!restart) return;
        Start();
        if (State == RecorderState.Recording) StateChanged?.Invoke(State, "Buffer restarted");
    }

    /// <summary>Saves the last minutes up to this moment and returns the file. Recording goes on.</summary>
    public async Task<string> SaveAsync()
    {
        long end = Clock.Now;
        DateTime at = DateTime.Now;
        string app = AppName.Foreground();
        if (State == RecorderState.Paused) throw new InvalidOperationException("Replay is off");

        // The newest frames and sound are still being encoded.
        while (!buffer.HasReached(end) && Clock.Now - end < Clock.Second / 2) await Task.Delay(10).ConfigureAwait(false);
        using var footage = buffer.Snapshot(end) ?? throw new InvalidOperationException("Nothing recorded yet");
        var snapshot = footage;
        VideoFormat format;
        byte[] audioConfig;
        string folder;
        lock (gate)
        {
            if (video is { SequenceHeader.Length: > 0 }) sequenceHeader = video.SequenceHeader;
            format = new VideoFormat(size, settings.Fps, sequenceHeader);
            audioConfig = audio?.AudioConfig ?? [];
            folder = settings.SaveFolder;
        }
        if (audioConfig.Length == 0) snapshot = snapshot with { Audio = [] };
        string file = await saver.SaveAsync(snapshot, format, audioConfig, folder, app, at).ConfigureAwait(false);
        Log.Info($"saved {TimeSpan.FromTicks(snapshot.End - snapshot.Start).TotalSeconds:0.0} s in {TimeSpan.FromTicks(Clock.Now - end).TotalSeconds:0.0} s: {file}");
        return file;
    }

    void OnBufferProblem(string problem)
    {
        Log.Info($"footage cannot be written: {problem}");
        StateChanged?.Invoke(State, "Not enough disk space, or the drive has a problem");
    }

    VideoPipeline CreateVideo()
    {
        var pipeline = new VideoPipeline(size, settings.Fps, settings.BitrateMbps, buffer.AddVideo);
        pipeline.Faulted += OnVideoFault;
        return pipeline;
    }

    /// <summary>Replaces only the video side, for example after a graphics driver reset. The buffer stays.</summary>
    internal void OnVideoFault(VideoPipeline broken, Exception reason)
    {
        Log.Error("video restarting", reason);
        bool told = false;
        while (true)
        {
            lock (gate)
            {
                if (disposed || video != broken && video != null || State == RecorderState.Paused) return;
                try
                {
                    if (video != null)
                    {
                        if (video.SequenceHeader.Length > 0) sequenceHeader = video.SequenceHeader;
                        video.Dispose();
                        video = null;
                    }
                    video = CreateVideo();
                    State = RecorderState.Recording;
                    break;
                }
                catch (Exception e)
                {
                    if (!told) Log.Error("video could not restart yet", e);
                    State = RecorderState.Failed;
                }
            }
            if (!told) StateChanged?.Invoke(RecorderState.Failed, "Screen recording stopped, retrying");
            told = true;
            Thread.Sleep(1000);
        }
        if (told) StateChanged?.Invoke(RecorderState.Recording, "Screen recording is back");
    }

    void StopPipelines()
    {
        video?.Dispose();
        audio?.Dispose();
        video = null;
        audio = null;
        sequenceHeader = [];
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            StopPipelines();
            buffer.Dispose();
        }
    }

    /// <summary>The resolution chosen in Windows, even while a game has switched the monitor to another one.</summary>
    static Size MainMonitorSize()
    {
        var mode = new DevMode { Size = (ushort)Marshal.SizeOf<DevMode>() };
        const int registrySettings = -2;
        if (EnumDisplaySettings(null, registrySettings, ref mode) && mode.Width > 0) return new Size((int)mode.Width & ~1, (int)mode.Height & ~1);
        var bounds = Screen.PrimaryScreen!.Bounds;
        return new Size(bounds.Width & ~1, bounds.Height & ~1);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "EnumDisplaySettingsW")]
    static extern bool EnumDisplaySettings(string? device, int mode, ref DevMode result);

    [StructLayout(LayoutKind.Explicit, Size = 220)]
    struct DevMode
    {
        [FieldOffset(68)] public ushort Size;
        [FieldOffset(172)] public uint Width;
        [FieldOffset(176)] public uint Height;
    }
}
