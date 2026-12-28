using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace InstantReplay.Saving;

/// <summary>Names the folder a clip goes into after the game or app in front.</summary>
static class AppName
{
    const string Desktop = "Desktop";
    const int MaxLength = 80;

    static readonly HashSet<string> shell = new(StringComparer.OrdinalIgnoreCase)
        { "explorer", "SearchHost", "StartMenuExperienceHost", "ShellExperienceHost", "ShellHost", "LockApp", "LogonUI", "InstantReplay" };

    static readonly HashSet<string> reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static string Foreground()
    {
        string? path = PathOf(GetForegroundWindow());
        if (path == null) return Desktop;
        string? description = null;
        try { description = FileVersionInfo.GetVersionInfo(path).FileDescription; }
        catch (FileNotFoundException) { }
        return ToFolder(description, Path.GetFileNameWithoutExtension(path));
    }

    public static string ToFolder(string? description, string? processName)
    {
        if (processName == null || shell.Contains(processName)) return Desktop;
        string name = Clean(description);
        if (name.Length == 0) name = Clean(processName);
        if (name.Length == 0) return Desktop;
        return reserved.Contains(name) ? name + "_" : name;
    }

    static string Clean(string? name)
    {
        if (name == null) return "";
        var invalid = Path.GetInvalidFileNameChars();
        string clean = string.Concat(name.Where(c => !invalid.Contains(c))).Trim(' ', '.');
        return clean.Length > MaxLength ? clean[..MaxLength].TrimEnd(' ', '.') : clean;
    }

    static string? PathOf(IntPtr window)
    {
        if (window == IntPtr.Zero) return null;
        GetWindowThreadProcessId(window, out uint pid);
        string? path = PathOf(pid);
        // Store apps are shown inside a frame owned by Windows; the app itself owns a child window.
        if (path != null && Path.GetFileName(path).Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
            EnumChildWindows(window, (child, _) =>
            {
                GetWindowThreadProcessId(child, out uint childPid);
                if (childPid == pid) return true;
                path = PathOf(childPid) ?? path;
                return false;
            }, 0);
        return path;
    }

    static string? PathOf(uint pid)
    {
        // Limited access also works for games protected by anti-cheat.
        IntPtr process = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            var path = new StringBuilder(1024);
            int length = path.Capacity;
            return QueryFullProcessImageName(process, 0, path, ref length) ? path.ToString() : null;
        }
        finally { CloseHandle(process); }
    }

    delegate bool EnumWindowsCallback(IntPtr window, nint parameter);

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumWindowsCallback callback, nint parameter);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
    static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref int length);
}
