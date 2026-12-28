using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace InstantReplay.Audio;

/// <summary>Everything the PC plays, never a microphone. Follows the default output device by itself.</summary>
sealed class LoopbackSource : IDisposable
{
    readonly CancellationTokenSource stop = new();
    readonly Thread thread;

    public LoopbackSource() => thread = new Thread(Run) { IsBackground = true, Name = "PC audio", Priority = ThreadPriority.AboveNormal };

    /// <summary>The time of the first sample, and 48 kHz stereo samples. Nothing arrives while the PC is silent.</summary>
    public event Action<long, short[]>? Samples;

    public void Start() => thread.Start();

    void Run()
    {
        string? lastProblem = null;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                Capture(() => lastProblem = null);
            }
            catch (Exception e)
            {
                // Without any output device this repeats every half second, so only a new problem is logged.
                if (e.Message != lastProblem) Log.Info($"PC audio reconnecting: {e.Message}");
                lastProblem = e.Message;
                stop.Token.WaitHandle.WaitOne(500);
            }
        }
    }

    /// <summary>Captures from the current default device until it changes or fails.</summary>
    void Capture(Action working)
    {
        using var enumerator = new MMDeviceEnumerator();
        var watcher = new DefaultDeviceWatcher();
        enumerator.RegisterEndpointNotificationCallback(watcher);
        try
        {
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            using var client = device.AudioClient;
            var format = At48k(client.MixFormat);
            client.Initialize(AudioClientShareMode.Shared,
                AudioClientStreamFlags.Loopback | AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality,
                Clock.Second / 2, 0, format, Guid.Empty);
            using var capture = client.AudioCaptureClient;
            client.Start();
            working();
            while (!stop.IsCancellationRequested && !watcher.Changed)
            {
                while (capture.GetNextPacketSize() > 0) ReadPacket(capture, format.Channels);
                Thread.Sleep(10);
            }
            client.Stop();
        }
        finally { enumerator.UnregisterEndpointNotificationCallback(watcher); }
    }

    /// <summary>The device's own speaker layout, with only the sample rate changed.</summary>
    static WaveFormat At48k(WaveFormat mix)
    {
        IntPtr p = WaveFormat.MarshalToPtr(mix);
        try
        {
            Marshal.WriteInt32(p, 4, AudioTimeline.Rate); // nSamplesPerSec
            Marshal.WriteInt32(p, 8, AudioTimeline.Rate * mix.BlockAlign); // nAvgBytesPerSec
            return WaveFormat.MarshalFromPtr(p);
        }
        finally { Marshal.FreeHGlobal(p); }
    }

    unsafe void ReadPacket(AudioCaptureClient capture, int channels)
    {
        IntPtr data = capture.GetBuffer(out int frames, out var flags, out _, out long time);
        // Windows mixes shared sound as 32-bit float on every device.
        var samples = flags.HasFlag(AudioClientBufferFlags.Silent)
            ? new short[frames * 2]
            : Downmix.ToStereo(new ReadOnlySpan<float>((void*)data, frames * channels), channels);
        capture.ReleaseBuffer(frames);
        if (flags.HasFlag(AudioClientBufferFlags.TimestampError)) time = Clock.Now - frames * Clock.Second / AudioTimeline.Rate;
        if (frames > 0) Samples?.Invoke(time, samples);
    }

    public void Dispose()
    {
        stop.Cancel();
        if (thread.IsAlive) thread.Join(2000);
    }

    sealed class DefaultDeviceWatcher : IMMNotificationClient
    {
        volatile bool changed;
        public bool Changed => changed;
        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string id) => changed |= flow == DataFlow.Render && role == Role.Multimedia;
        public void OnDeviceStateChanged(string id, DeviceState state) { }
        public void OnDeviceAdded(string id) { }
        public void OnDeviceRemoved(string id) { }
        public void OnPropertyValueChanged(string id, PropertyKey key) { }
    }
}
