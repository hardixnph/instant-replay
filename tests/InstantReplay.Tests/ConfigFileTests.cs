using InstantReplay.Config;

namespace InstantReplay.Tests;

public class ConfigFileTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "InstantReplayTests", Guid.NewGuid().ToString("N"));
    string FilePath => Path.Combine(dir, "config.ini");

    ConfigFile Open(string? text = null)
    {
        Directory.CreateDirectory(dir);
        if (text != null) File.WriteAllText(FilePath, text);
        return new ConfigFile(FilePath);
    }

    static void Until(Func<bool> done)
    {
        for (int i = 0; i < 60 && !done(); i++) Thread.Sleep(50);
    }

    public void Dispose() => Directory.Delete(dir, true);

    [Fact]
    public void MissingFile_IsCreatedWithDefaults()
    {
        using var c = Open();
        Assert.Equal(5, c.Current.Minutes);
        Assert.Equal(60, c.Current.Fps);
        Assert.Equal(30, c.Current.BitrateMbps);
        Assert.Equal("Alt+F10", c.Current.HotkeySave);
        Assert.Equal("Alt+Shift+F10", c.Current.HotkeyToggle);
        Assert.True(c.Current.SaveSound);
        Assert.False(c.Current.StartWithWindows);
        using var again = new ConfigFile(FilePath);
        Assert.Equal(c.Current, again.Current);
        Assert.Null(again.LastProblem);
    }

    [Theory]
    [InlineData("minutes = 99", "minutes")]
    [InlineData("minutes = 0", "minutes")]
    [InlineData("minutes = five", "minutes")]
    [InlineData("fps = 144", "fps")]
    [InlineData("bitrate_mbps = 51", "bitrate_mbps")]
    [InlineData("hotkey_save = Banana", "hotkey_save")]
    [InlineData("save_folder = Replays", "save_folder")]
    [InlineData("save_sound = maybe", "save_sound")]
    [InlineData("microphone = true", "microphone")]
    public void BadValue_KeepsLastGoodAndReportsKey(string line, string key)
    {
        using var c = Open();
        var before = c.Current;
        string? problem = null;
        c.Problem += p => problem = p;
        File.WriteAllText(FilePath, line);
        Until(() => problem != null);
        Assert.Contains(key, problem);
        Assert.Equal(before, c.Current);
    }

    [Fact]
    public void BadValueAtStart_UsesDefaultAndIsReported()
    {
        using var c = Open("minutes = 99\nfps = 30");
        Assert.Equal(5, c.Current.Minutes);
        Assert.Equal(30, c.Current.Fps);
        Assert.Contains("minutes", c.LastProblem);
    }

    [Fact]
    public void TruncatedFile_KeepsLastGoodForMissingKeys()
    {
        using var c = Open("minutes = 2\nfps = 30\nbitrate_mbps = 15");
        int changes = 0;
        c.Changed += (_, _) => changes++;
        File.WriteAllText(FilePath, "minutes = 3\nfp");
        Until(() => changes > 0);
        Assert.Equal((3, 30, 15), (c.Current.Minutes, c.Current.Fps, c.Current.BitrateMbps));
    }

    [Fact]
    public void LockedFile_IsRetriedWithoutThrowing()
    {
        using var c = Open("minutes = 2");
        using (var hold = new FileStream(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            hold.SetLength(0);
            hold.Write("minutes = 4"u8);
            hold.Flush();
            Thread.Sleep(700);
            Assert.Equal(2, c.Current.Minutes);
        }
        Until(() => c.Current.Minutes == 4);
        Assert.Equal(4, c.Current.Minutes);
    }

    [Fact]
    public void Set_ChangesOnlyThatLine()
    {
        using var c = Open("# mine\nfps = 30   # low\n\nminutes = 2   # short\nbitrate_mbps = 15\n");
        c.Set("minutes", "10");
        Assert.Equal(10, c.Current.Minutes);
        Assert.Equal("# mine\nfps = 30   # low\n\nminutes = 10   # short\nbitrate_mbps = 15\n", File.ReadAllText(FilePath).ReplaceLineEndings("\n"));
        c.Set("save_sound", "false");
        Assert.False(c.Current.SaveSound);
        Assert.Contains("save_sound = false", File.ReadAllText(FilePath));
    }

    [Fact]
    public void ExternalEdit_RaisesChangedOnce()
    {
        using var c = Open("minutes = 2");
        var seen = new List<(int, int)>();
        c.Changed += (from, to) => { lock (seen) seen.Add((from.Minutes, to.Minutes)); };
        for (int i = 0; i < 4; i++) { File.WriteAllText(FilePath, "minutes = 7"); Thread.Sleep(40); }
        Thread.Sleep(1000);
        Assert.Equal([(2, 7)], seen);
    }

    [Fact]
    public void SaveFolder_ExpandsEnvironmentVariables()
    {
        using var c = Open(@"save_folder = %USERPROFILE%\Clips #1   # comment");
        Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + @"\Clips #1", c.Current.SaveFolder);
    }

    [Theory]
    [InlineData(@"D:\My clips")]
    [InlineData(@"D:\Clips # best")]
    [InlineData(@"D:\It's mine '")]
    [InlineData(@"D:\Čičak")]
    [InlineData(@"D:\")]
    public void ChosenFolder_IsReadBackExactly(string folder)
    {
        using (var config = Open())
        {
            config.Set("save_folder", folder);
            config.Set("save_folder", folder); // replacing it again must work too
            Assert.Equal(folder, config.Current.SaveFolder);
        }
        using var again = Open();
        Assert.Equal(folder, again.Current.SaveFolder);
        Assert.Null(again.LastProblem);
    }
}

public class HotkeyTests
{
    [Theory]
    [InlineData("Alt+F10", 1u, Keys.F10)]
    [InlineData("alt + shift + f10", 5u, Keys.F10)]
    [InlineData("Ctrl+Win+R", 10u, Keys.R)]
    [InlineData("Ctrl+1", 2u, Keys.D1)]
    [InlineData("F9", 0u, Keys.F9)]
    public void Parses(string text, uint modifiers, Keys key)
    {
        Assert.True(Hotkey.TryParse(text, out var hotkey));
        Assert.Equal(new Hotkey(modifiers, key), hotkey);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Alt+")]
    [InlineData("Banana")]
    [InlineData("Alt")]
    [InlineData("A")]          // would swallow a letter while typing
    [InlineData("Shift+A")]
    [InlineData("Alt+F10+F9")]
    [InlineData("Alt+123")]
    public void Rejects(string text) => Assert.False(Hotkey.TryParse(text, out _));
}
