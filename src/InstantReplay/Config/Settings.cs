namespace InstantReplay.Config;

record Settings(int Minutes, int Fps, int BitrateMbps, string SaveFolder, string HotkeySave, string HotkeyToggle, bool SaveSound, bool StartWithWindows)
{
    public static Settings Default { get; } = new(5, 60, 30,
        Environment.ExpandEnvironmentVariables(@"%USERPROFILE%\Videos\Replays"), "Alt+F10", "Alt+Shift+F10", true, false);

    /// <summary>These settings with one value replaced, or null when the key or value is not valid.</summary>
    public Settings? With(string key, string value)
    {
        int number = int.TryParse(value, out int n) ? n : -1;
        bool? flag = value.ToLowerInvariant() switch { "true" or "yes" or "on" => true, "false" or "no" or "off" => false, _ => null };
        string folder = Environment.ExpandEnvironmentVariables(value);
        return key.ToLowerInvariant() switch
        {
            "minutes" when number is >= 1 and <= 10 => this with { Minutes = number },
            "fps" when number is 30 or 60 => this with { Fps = number },
            "bitrate_mbps" when number is >= 5 and <= 50 => this with { BitrateMbps = number },
            "save_folder" when Path.IsPathFullyQualified(folder) => this with { SaveFolder = folder },
            "hotkey_save" when Hotkey.TryParse(value, out _) => this with { HotkeySave = value },
            "hotkey_toggle" when Hotkey.TryParse(value, out _) => this with { HotkeyToggle = value },
            "save_sound" when flag != null => this with { SaveSound = flag.Value },
            "start_with_windows" when flag != null => this with { StartWithWindows = flag.Value },
            _ => null,
        };
    }
}
