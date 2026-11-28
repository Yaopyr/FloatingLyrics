namespace FloatingLyrics.Core.Windows;

public class NeteaseInstallTests
{
    [Fact]
    public void Locate_PrefersExistingRegistryPath()
    {
        var existing = new HashSet<string> { @"C:\A\cloudmusic.exe", @"C:\B\cloudmusic.exe" };
        Assert.Equal(
            @"C:\A\cloudmusic.exe",
            NeteaseInstall.Locate(@"C:\A\cloudmusic.exe", [@"C:\B\cloudmusic.exe"], existing.Contains));
    }

    [Fact]
    public void Locate_FallsBackToFirstExistingPath()
    {
        Assert.Equal(
            @"C:\B\cloudmusic.exe",
            NeteaseInstall.Locate(
                null,
                [@"C:\A\cloudmusic.exe", @"C:\B\cloudmusic.exe"],
                p => p == @"C:\B\cloudmusic.exe"));
    }

    [Fact]
    public void Locate_ReturnsNull_WhenNothingExists()
    {
        Assert.Null(NeteaseInstall.Locate(null, [@"C:\A\cloudmusic.exe"], _ => false));
    }
}
