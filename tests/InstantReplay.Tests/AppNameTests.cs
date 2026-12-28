using InstantReplay.Saving;

namespace InstantReplay.Tests;

public class AppNameTests
{
    [Theory]
    [InlineData("League of Legends (TM) Client", "League of Legends", "League of Legends (TM) Client")]
    [InlineData(null, "cs2", "cs2")]
    [InlineData("  ", "gta_sa", "gta_sa")]
    [InlineData("Windows Explorer", "explorer", "Desktop")]
    [InlineData("Windows Start Experience Host", "StartMenuExperienceHost", "Desktop")]
    [InlineData(null, null, "Desktop")]
    [InlineData("A: B/C?", "x", "A BC")]
    [InlineData("..\\..\\Windows", "x", "Windows")]
    [InlineData("CON", "x", "CON_")]
    [InlineData("Game Inc. ", "x", "Game Inc")]
    [InlineData("???", "game", "game")]
    public void MakesASafeFolderName(string? description, string? process, string folder) =>
        Assert.Equal(folder, AppName.ToFolder(description, process));

    [Fact]
    public void VeryLongNames_AreShortened() => Assert.Equal(80, AppName.ToFolder(new string('x', 300), "x").Length);

    [Fact]
    public void Foreground_AlwaysGivesAName() => Assert.NotEmpty(AppName.Foreground());
}
