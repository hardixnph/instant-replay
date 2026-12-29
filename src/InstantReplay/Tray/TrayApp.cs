using System.Diagnostics;
using System.Drawing.Drawing2D;
using InstantReplay.Config;
using InstantReplay.Saving;
using Microsoft.Win32;

namespace InstantReplay.Tray;

/// <summary>The tray icon and its menu, hotkeys and messages. All of it runs on the one UI thread.</summary>
sealed class TrayApp : ApplicationContext
{
    static readonly Color Red = Color.FromArgb(229, 57, 53), Grey = Color.FromArgb(140, 140, 140), Yellow = Color.FromArgb(251, 192, 45);

    readonly ConfigFile config;
    readonly Recorder recorder;
    readonly Hotkeys hotkeys = new();
    readonly Toast toast = new();
    readonly NotifyIcon tray = new();
    readonly SynchronizationContext ui;
    readonly Dictionary<RecorderState, Icon> icons = new()
    {
        [RecorderState.Recording] = Dot(Red), [RecorderState.Paused] = Dot(Grey), [RecorderState.Failed] = Dot(Yellow),
    };

    bool choosing;

    public TrayApp(ConfigFile config)
    {
        this.config = config;
        ui = SynchronizationContext.Current!;
        _ = toast.Handle;
        recorder = new Recorder(config.Current);
        recorder.StateChanged += (state, message) => ui.Post(_ => ShowState(state, message), null);
        config.Changed += (before, after) => ui.Post(_ => Apply(before, after), null);
        config.Problem += problem => ui.Post(_ => Problem("Check config.ini", problem), null);
        SystemEvents.PowerModeChanged += OnPowerMode;

        tray.ContextMenuStrip = new ContextMenuStrip();
        tray.ContextMenuStrip.Opening += (_, e) => { BuildMenu(tray.ContextMenuStrip); e.Cancel = false; };
        BuildMenu(tray.ContextMenuStrip);
        ShowState(RecorderState.Paused, null);
        tray.Visible = true;

        SetAutostart();
        if (config.LastProblem != null) Problem("Check config.ini", config.LastProblem);
        RegisterHotkeys();
        recorder.Start();
    }

    void BuildMenu(ContextMenuStrip menu)
    {
        var s = config.Current;
        bool off = recorder.State == RecorderState.Paused;
        menu.Items.Clear();
        menu.Items.Add(new ToolStripMenuItem("Save replay", null, (_, _) => Save()) { ShortcutKeyDisplayString = s.HotkeySave, Enabled = !off });
        menu.Items.Add(new ToolStripMenuItem(off ? "Resume" : "Pause", null, (_, _) => Toggle()) { ShortcutKeyDisplayString = s.HotkeyToggle });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Choices("Length", "minutes", s.Minutes, (1, "1 minute"), (2, "2 minutes"), (5, "5 minutes"), (10, "10 minutes")));
        menu.Items.Add(Choices("FPS", "fps", s.Fps, (30, "30"), (60, "60")));
        menu.Items.Add(Choices("Quality", "bitrate_mbps", s.BitrateMbps, (15, "Low (15 Mbps)"), (30, "Medium (30 Mbps)"), (50, "High (50 Mbps)")));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Open folder", null, (_, _) => { Directory.CreateDirectory(config.Current.SaveFolder); Open(config.Current.SaveFolder); });
        menu.Items.Add(new ToolStripMenuItem("Choose folder...", null, (_, _) => ChooseFolder()) { ToolTipText = s.SaveFolder, Enabled = !choosing });
        menu.Items.Add("Open config", null, (_, _) => Open(config.FilePath));
        menu.Items.Add(new ToolStripMenuItem("Start with Windows", null, (_, _) => Set("start_with_windows", s.StartWithWindows ? "false" : "true")) { Checked = s.StartWithWindows });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitThread());
    }

    ToolStripMenuItem Choices(string text, string key, int current, params (int Value, string Text)[] choices)
    {
        var item = new ToolStripMenuItem(text);
        foreach (var (value, label) in choices)
            item.DropDownItems.Add(new ToolStripMenuItem(label, null, (_, _) => Set(key, value.ToString())) { Checked = value == current });
        // A value typed into the config file is shown too.
        if (choices.All(c => c.Value != current)) item.DropDownItems.Add(new ToolStripMenuItem($"{current} (config file)") { Checked = true });
        return item;
    }

    void ChooseFolder()
    {
        if (choosing) return;
        choosing = true;
        try
        {
            using var dialog = new FolderBrowserDialog
            {
                Description = "Where should replays be saved?", UseDescriptionForTitle = true, InitialDirectory = config.Current.SaveFolder,
            };
            if (dialog.ShowDialog() != DialogResult.OK) return;
            if (!ReplaySaver.CanSaveTo(dialog.SelectedPath))
            {
                Problem("Replays cannot be saved there", "Choose another folder");
                return;
            }
            Set("save_folder", dialog.SelectedPath);
            toast.Show("Replays are now saved in", config.Current.SaveFolder, Red);
        }
        finally { choosing = false; }
    }

    void Set(string key, string value)
    {
        try { config.Set(key, value); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Problem("Could not change config.ini", e.Message); }
    }

    void Apply(Settings before, Settings after)
    {
        recorder.Apply(after);
        RegisterHotkeys();
        if (before.StartWithWindows != after.StartWithWindows) SetAutostart();
        ShowState(recorder.State, null);
    }

    void SetAutostart()
    {
        try { Autostart.Set(config.Current.StartWithWindows); }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException) { Log.Error("start with Windows could not be changed", e); }
    }

    void RegisterHotkeys()
    {
        // Both go first, so two hotkeys can be swapped.
        hotkeys.Unregister(1);
        hotkeys.Unregister(2);
        Register(1, config.Current.HotkeySave, Save);
        Register(2, config.Current.HotkeyToggle, Toggle);
    }

    void Register(int id, string text, Action action)
    {
        if (!hotkeys.Register(id, text, action)) Problem($"{text} is used by another program", "Close it, or change the hotkey in config.ini");
    }

    async void Save()
    {
        try
        {
            string file = await recorder.SaveAsync();
            if (config.Current.SaveSound) Toast.PlayChime();
            toast.Show("Replay saved", $"{Path.GetFileName(Path.GetDirectoryName(file))}  ·  last {config.Current.Minutes} min", Color.FromArgb(118, 185, 0));
        }
        catch (Exception e)
        {
            if (e is not InvalidOperationException) Log.Error("replay not saved", e);
            toast.Show("Replay not saved", e.Message, Yellow);
        }
    }

    void Toggle()
    {
        if (recorder.State == RecorderState.Paused)
        {
            recorder.Start();
            if (recorder.State == RecorderState.Recording) toast.Show("Replay on", "", Red);
        }
        else
        {
            recorder.Pause();
            toast.Show("Replay off", "", Grey);
        }
    }

    void ShowState(RecorderState state, string? message)
    {
        tray.Icon = icons[state];
        tray.Text = state switch
        {
            RecorderState.Recording => $"Instant Replay: last {config.Current.Minutes} min",
            RecorderState.Paused => "Instant Replay: off",
            _ => "Instant Replay: not recording",
        };
        if (message != null) toast.Show(state == RecorderState.Failed ? "Not recording" : "Instant Replay", message, state == RecorderState.Failed ? Yellow : Red);
    }

    void Problem(string title, string detail)
    {
        Log.Info($"{title}: {detail}");
        toast.Show(title, detail, Yellow);
    }

    void OnPowerMode(object sender, PowerModeChangedEventArgs e)
    {
        // Time asleep must not become a long frozen stretch in the next clip.
        if (e.Mode == PowerModes.Resume) ui.Post(_ => { if (recorder.State != RecorderState.Paused) recorder.Start(); }, null);
    }

    static void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception e) { Log.Error($"could not open {path}", e); }
    }

    static Icon Dot(Color color)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(Color.White, 3);
            using var brush = new SolidBrush(color);
            g.DrawArc(pen, 4, 5, 24, 24, 270, 290);
            g.FillPolygon(Brushes.White, [new PointF(17, 0), new PointF(17, 11), new PointF(9, 5.5f)]);
            g.FillEllipse(brush, 9, 10, 14, 14);
        }
        return Icon.FromHandle(bitmap.GetHicon());
    }

    protected override void ExitThreadCore()
    {
        SystemEvents.PowerModeChanged -= OnPowerMode;
        tray.Visible = false;
        tray.Dispose();
        hotkeys.Dispose();
        config.Dispose();
        recorder.Dispose();
        toast.Dispose();
        base.ExitThreadCore();
    }
}
