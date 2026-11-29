namespace FloatingLyrics.Core.Netease;

public class NeteaseSessionFilterTests
{
    [Theory]
    [InlineData("CloudMusic.exe", true)]
    [InlineData("cloudmusic.exe", true)]
    [InlineData("netease-cloud-music_1.0.0_x64__abc", true)]
    [InlineData("网易云音乐", true)]
    [InlineData("OrpheusBrowserHost.exe", true)]
    [InlineData("Orpheus.exe", true)]
    [InlineData("Spotify.exe", false)]
    [InlineData(null, false)]
    public void IsNetease_MatchesKnownSourceIds(string? aumid, bool expected)
    {
        Assert.Equal(expected, NeteaseSessionFilter.IsNetease(aumid));
    }
}
