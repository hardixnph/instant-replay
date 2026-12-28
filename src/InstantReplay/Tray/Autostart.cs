using Microsoft.Win32;

namespace InstantReplay.Tray;

static class Autostart
{
    public static void Set(bool enabled, string name = "InstantReplay")
    {
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        if (enabled) key.SetValue(name, $"\"{Environment.ProcessPath}\"");
        else key.DeleteValue(name, false);
    }
}
