using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Matching;

namespace FloatingLyrics.Core.Lyrics.Providers.Qq;

public class QqLyricsProviderTests
{
    [Fact]
    public void Metadata_DeclaresWordTimedStub()
    {
        var provider = new QqLyricsProvider();

        Assert.Equal("qq", provider.Id);
        Assert.Equal("QQ音乐", provider.DisplayName);
        Assert.Equal(LyricsCapabilities.WordTimed, provider.Capabilities);
    }

    [Fact]
    public async Task SearchAsync_ReturnsEmptyWithoutThrowing()
    {
        var provider = new QqLyricsProvider();

        var results = await provider.SearchAsync(
            new NowPlayingSong("x", "y", TimeSpan.Zero),
            default);

        Assert.Empty(results);
    }

    [Fact]
    public async Task FetchAsync_ReturnsNullWithoutThrowing()
    {
        var provider = new QqLyricsProvider();

        var payload = await provider.FetchAsync(
            new LyricsTrackCandidate("1", "x", "y", TimeSpan.Zero),
            default);

        Assert.Null(payload);
    }
}
