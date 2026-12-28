using System.Runtime.InteropServices;
using InstantReplay.Config;

namespace InstantReplay.Tray;

/// <summary>System-wide hotkeys. They work whichever window is in front and never move the focus.</summary>
sealed class Hotkeys : NativeWindow, IDisposable
{
    readonly Dictionary<int, Action> actions = [];

    public Hotkeys() => CreateHandle(new CreateParams { Parent = -3 /* HWND_MESSAGE */ });

    /// <summary>False when another program already owns this hotkey.</summary>
    public bool Register(int id, string text, Action action)
    {
        Unregister(id);
        if (!Hotkey.TryParse(text, out var hotkey)) return false;
        const uint noRepeat = 0x4000;
        if (!RegisterHotKey(Handle, id, hotkey.Modifiers | noRepeat, (uint)hotkey.Key)) return false;
        actions[id] = action;
        return true;
    }

    public void Unregister(int id)
    {
        if (actions.Remove(id)) UnregisterHotKey(Handle, id);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312 /* WM_HOTKEY */ && actions.TryGetValue((int)m.WParam, out var action)) action();
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        foreach (int id in actions.Keys.ToArray()) Unregister(id);
        DestroyHandle();
    }

    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window, int id);
}
