using System.Text.RegularExpressions;

namespace InstantReplay.Config;

/// <summary>The settings file. Edits made in any editor apply as soon as they are saved.</summary>
sealed partial class ConfigFile : IDisposable
{
    const string Template = """
        # Instant Replay settings. Changes apply when you save this file.

        # How much to keep, in minutes: 1 to 10
        minutes = 5

        # 30 or 60
        fps = 60

        # Quality in megabits per second: 5 to 50. Disk space used while recording is about minutes x this x 7.5 MB.
        bitrate_mbps = 30

        # Clips go into a folder per game or app inside this one. The tray menu can change it too.
        save_folder = %USERPROFILE%\Videos\Replays

        # Save the replay / turn replay on or off
        hotkey_save = Alt+F10
        hotkey_toggle = Alt+Shift+F10

        # Play a short sound when a replay is saved: true or false
        save_sound = true

        start_with_windows = false

        """;

    readonly Lock gate = new();
    readonly FileSystemWatcher watcher;
    readonly System.Threading.Timer reload;
    bool disposed;

    public ConfigFile(string path)
    {
        FilePath = path;
        string folder = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(folder);
        if (!File.Exists(path)) File.WriteAllText(path, Template.ReplaceLineEndings());
        reload = new System.Threading.Timer(_ => Reload());
        watcher = new FileSystemWatcher(folder, Path.GetFileName(path));
        watcher.Changed += Schedule;
        watcher.Created += Schedule;
        watcher.Renamed += Schedule;
        watcher.EnableRaisingEvents = true;
        Reload();
    }

    public string FilePath { get; }

    public Settings Current { get; private set; } = Settings.Default;

    /// <summary>What was wrong with the file when last read, or null.</summary>
    public string? LastProblem { get; private set; }

    /// <summary>Old and new settings. Raised on a background thread for edits to the file.</summary>
    public event Action<Settings, Settings>? Changed;

    public event Action<string>? Problem;

    public void Set(string key, string value)
    {
        lock (gate)
        {
            if (Current.With(key, value) == null) throw new ArgumentException($"{value} is not valid for {key}");
            if (value.Contains('#') || value.EndsWith('\'')) value = $"\"{value}\""; // or it would be read as a comment or a quote
            var lines = File.ReadAllLines(FilePath).ToList();
            int index = lines.FindIndex(l => LinePattern().Match(l) is { Success: true } m && m.Groups["key"].Value.Equals(key, StringComparison.OrdinalIgnoreCase));
            if (index < 0) lines.Add($"{key} = {value}");
            else
            {
                var old = LinePattern().Match(lines[index]).Groups["value"];
                lines[index] = lines[index][..old.Index] + value + lines[index][(old.Index + old.Length)..];
            }
            string temporary = FilePath + ".new";
            File.WriteAllLines(temporary, lines);
            File.Move(temporary, FilePath, true);
        }
        Reload();
    }

    void Schedule(object sender, FileSystemEventArgs e)
    {
        lock (gate) if (!disposed) reload.Change(300, Timeout.Infinite);
    }

    void Reload()
    {
        Settings before, after;
        string? problem = null;
        lock (gate)
        {
            if (disposed) return;
            string[] lines;
            try { lines = File.ReadAllLines(FilePath); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                reload.Change(300, Timeout.Infinite); // an editor still holds it
                return;
            }
            before = after = Current;
            foreach (string line in lines)
            {
                if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#')) continue;
                var match = LinePattern().Match(line);
                var next = match.Success ? after.With(match.Groups["key"].Value, Unquote(match.Groups["value"].Value)) : null;
                if (next == null) problem ??= $"This line in config.ini was ignored: {line.Trim()}";
                else after = next;
            }
            Current = after;
            LastProblem = problem;
        }
        if (problem != null) Problem?.Invoke(problem);
        if (before != after) Changed?.Invoke(before, after);
    }

    // A comment after a value needs a space on both sides of its #, so folder names may contain one.
    [GeneratedRegex(@"^\s*(?<key>\w+)\s*=\s*(?<value>""[^""]*""|.*?)\s*(\s#(\s.*)?)?$")]
    private static partial Regex LinePattern();

    static string Unquote(string value) => value is ['"', .., '"'] or ['\'', .., '\''] ? value[1..^1] : value;

    public void Dispose()
    {
        lock (gate) disposed = true;
        watcher.Dispose();
        reload.Dispose();
    }
}
