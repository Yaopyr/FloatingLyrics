using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Matching;

namespace FloatingLyrics.Core.Lyrics.Providers.Netease;

public class NeteaseLyricsProviderTests
{
    [Fact]
    public void Metadata_MatchesContract()
    {
        using var provider = new NeteaseLyricsProvider();

        Assert.Equal("netease", provider.Id);
        Assert.Equal("网易云音乐", provider.DisplayName);
        Assert.Equal(
            LyricsCapabilities.LineTimed | LyricsCapabilities.WordTimed,
            provider.Capabilities);
    }

    [Fact]
    public async Task SearchAsync_MatchesSongAndCachesMatch()
    {
        var handler = new StubHandler("""
            {"result":{"songs":[
              {"id":42,"name":"起风了","ar":[{"name":"买辣椒也用券"}],"dt":325000}
            ]}}
            """);
        var matchPath = Path.Combine(Path.GetTempPath(), "fl-t13-" + Guid.NewGuid().ToString("N") + ".json");
        using var provider = new NeteaseLyricsProvider(matchCachePath: matchPath, handler: handler);

        var song = new NowPlayingSong("起风了", "买辣椒也用券", TimeSpan.FromSeconds(325));

        var first = await provider.SearchAsync(song, default);
        var candidate = Assert.Single(first);
        Assert.Equal("42", candidate.TrackKey);

        var second = await provider.SearchAsync(song, default);
        Assert.Single(second);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task InvalidateCachedMatch_ForcesNextSearchToNetwork()
    {
        var handler = new StubHandler(
            """{"result":{"songs":[{"id":42,"name":"起风了","ar":[{"name":"买辣椒也用券"}],"dt":325000}]}}""",
            """{"result":{"songs":[{"id":42,"name":"起风了","ar":[{"name":"买辣椒也用券"}],"dt":325000}]}}""");
        var matchPath = Path.Combine(Path.GetTempPath(), "fl-t13-" + Guid.NewGuid().ToString("N") + ".json");
        using var provider = new NeteaseLyricsProvider(matchCachePath: matchPath, handler: handler);

        var song = new NowPlayingSong("起风了", "买辣椒也用券", TimeSpan.FromSeconds(325));
        await provider.SearchAsync(song, default);

        provider.InvalidateCachedMatch(song);
        await provider.SearchAsync(song, default);

        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task FetchAsync_UnknownTrackKey_ReturnsNull()
    {
        using var provider = new NeteaseLyricsProvider();

        var payload = await provider.FetchAsync(
            new LyricsTrackCandidate("not-a-number", "x", "y", TimeSpan.Zero),
            default);

        Assert.Null(payload);
    }
}
