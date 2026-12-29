using System.Diagnostics;
using System.Runtime.InteropServices;

namespace InstantReplay.Tests;

[CollectionDefinition("Hardware", DisableParallelization = true)]
public class HardwareCollection;

static class TestTools
{
    public static string Run(string exe, params string[] args)
    {
        var info = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in args) info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        var error = p.StandardError.ReadToEndAsync();
        string output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return output + error.Result;
    }

    public static string Probe(string file, string stream, string entry) =>
        Run("ffprobe", "-v", "error", "-select_streams", stream, "-show_entries", "stream=" + entry, "-of", "csv=p=0", file).Trim().TrimEnd(',');

    /// <summary>Average RGB colour of one decoded frame.</summary>
    public static (int R, int G, int B) FrameColour(string file, double second)
    {
        string raw = Path.ChangeExtension(file, $".{second:0.000}.rgb");
        Run("ffmpeg", "-v", "error", "-y", "-ss", second.ToString(System.Globalization.CultureInfo.InvariantCulture), "-i", file,
            "-frames:v", "1", "-vf", "scale=1:1:flags=area", "-f", "rawvideo", "-pix_fmt", "rgb24", raw);
        var b = File.ReadAllBytes(raw);
        File.Delete(raw);
        return (b[0], b[1], b[2]);
    }

    public static void Write(string file, List<InstantReplay.Buffer.EncodedPacket> packets, InstantReplay.Saving.VideoFormat format)
    {
        using var buffer = new InstantReplay.Buffer.ReplayBuffer(TimeSpan.FromMinutes(10), Path.Combine(Path.GetTempPath(), "InstantReplayTests", "packets"));
        foreach (var packet in packets) buffer.AddVideo(packet);
        using var footage = buffer.Snapshot(packets[^1].Pts)!;
        InstantReplay.Saving.Mp4Writer.Write(file, footage, format, []);
    }

    public static string TempFile(string name)
    {
        string dir = Path.Combine(Path.GetTempPath(), "InstantReplayTests");
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, $"{Guid.NewGuid():N}-{name}");
    }

    public static double MaxGapMs(IReadOnlyList<long> times, long from = long.MinValue, long to = long.MaxValue)
    {
        double max = 0;
        for (int i = 1; i < times.Count; i++)
            if (times[i] >= from && times[i - 1] <= to)
                max = Math.Max(max, (times[i] - times[i - 1]) / 10_000.0);
        return max;
    }
}

sealed class Stimulus : IDisposable
{
    readonly Process process;

    public Stimulus(string args)
    {
        string exe = Path.Combine(AppContext.BaseDirectory, "Stimulus.exe");
        process = Process.Start(new ProcessStartInfo(exe, args) { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false })!;
        var wait = Stopwatch.StartNew();
        while (process.MainWindowHandle == IntPtr.Zero && wait.ElapsedMilliseconds < 5000) { Thread.Sleep(50); process.Refresh(); }
        Window = process.MainWindowHandle;
        Assert.NotEqual(IntPtr.Zero, Window);
    }

    public IntPtr Window { get; }

    public string Command(string command)
    {
        process.StandardInput.WriteLine(command);
        process.StandardInput.Flush();
        return process.StandardOutput.ReadLine() ?? "";
    }

    [DllImport("user32.dll")] static extern void SwitchToThisWindow(IntPtr hwnd, bool altTab);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();

    public void BringToFront() => SwitchToThisWindow(Window, true);

    public void Dispose()
    {
        try { process.StandardInput.WriteLine("exit"); process.StandardInput.Flush(); } catch (IOException) { }
        if (!process.WaitForExit(3000)) process.Kill();
        process.Dispose();
    }
}
