namespace InstantReplay.Config;

/// <param name="Modifiers">RegisterHotKey flags: Alt 1, Ctrl 2, Shift 4, Win 8.</param>
readonly record struct Hotkey(uint Modifiers, Keys Key)
{
    public static bool TryParse(string text, out Hotkey hotkey)
    {
        hotkey = default;
        uint modifiers = 0;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        foreach (string part in parts[..^1])
        {
            uint flag = part.ToLowerInvariant() switch { "alt" => 1, "ctrl" or "control" => 2, "shift" => 4, "win" => 8, _ => 0 };
            if (flag == 0) return false;
            modifiers |= flag;
        }
        string name = parts[^1];
        if (name.Length == 1 && char.IsAsciiDigit(name[0])) name = "D" + name;
        if (name.Length == 0 || char.IsAsciiDigit(name[0]) || !Enum.TryParse(name, true, out Keys key) || !Enum.IsDefined(key)) return false;
        if (key is Keys.None or Keys.Alt or Keys.Control or Keys.Shift or Keys.Menu or Keys.ControlKey or Keys.ShiftKey or Keys.LWin or Keys.RWin) return false;
        bool ownKey = key is >= Keys.F1 and <= Keys.F24 or Keys.PrintScreen or Keys.Pause or Keys.Scroll;
        // Anything else without Alt, Ctrl or Win would stop that key from working for typing.
        if (!ownKey && (modifiers & ~4u) == 0) return false;
        hotkey = new Hotkey(modifiers, key);
        return true;
    }
}
