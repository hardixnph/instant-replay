using InstantReplay.Config;
using InstantReplay.Tray;
using Microsoft.Win32;

namespace InstantReplay.Tests;

public class TrayTests
{
    [Fact]
    public void HotkeyOwnedByAnotherProgram_IsReported()
    {
        const string rare = "Ctrl+Alt+Shift+F23";
        using var other = new Hotkeys();
        using var ours = new Hotkeys();
        Assert.True(other.Register(1, rare, () => { }));
        Assert.False(ours.Register(1, rare, () => { }));
        other.Unregister(1);
        Assert.True(ours.Register(1, rare, () => { }));
    }

    [Fact]
    public void Autostart_FollowsTheSetting()
    {
        const string name = "InstantReplayTest";
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true)!;
        try
        {
            Autostart.Set(true, name);
            Assert.Equal($"\"{Environment.ProcessPath}\"", key.GetValue(name));
            Autostart.Set(false, name);
            Assert.Null(key.GetValue(name));
            Autostart.Set(false, name);
        }
        finally { key.DeleteValue(name, false); }
    }
}
