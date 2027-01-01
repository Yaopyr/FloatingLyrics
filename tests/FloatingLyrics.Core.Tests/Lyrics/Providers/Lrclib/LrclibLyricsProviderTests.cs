using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Matching;

namespace FloatingLyrics.Core.Lyrics.Providers.Lrclib;

public class LrclibLyricsProviderTests
{
    private static readonly NowPlayingSong Song = new("起风了", "买辣椒也用券", TimeSpan.FromSeconds(325));

    private static readonly LyricsTrackCandidate Candidate =
        new("26265719", "起风了", "买辣椒也用券", TimeSpan.FromSeconds(325));

    private const string FetchedJson = """
        {"id":26265719,"trackName":"起风了","artistName":"买辣椒也用券","duration":325.0,
         "syncedLyrics":"[00:00.00] 背靠在树枝上","plainLyrics":"plain text"}
        """;

    private const string SearchJson = """
        [
          {"id":26265719,"trackName":"起风了","artistName":"买辣椒也用券","duration":325.0,"syncedLyrics":"[00:00.00] 背靠在树枝上"},
          {"id":1,"trackName":"风了","artistName":"别人","duration":200.0,"syncedLyrics":"[00:00.00] 别的歌词"}
        ]
        """;

    [Fact]
    public void Metadata_MatchesContract()
    {
        using var provider = new LrclibLyricsProvider();

        Assert.Equal("lrclib", provider.Id);
        Assert.Equal("LRCLIB", provider.DisplayName);
        Assert.Equal(LyricsCapabilities.LineTimed, provider.Capabilities);
    }

    [Fact]
    public async Task SearchAsync_MatchesSong_ReturnsQualifiedCandidate()
    {
        var handler = new LrclibStubHandler(SearchJson);
        using var provider = new LrclibLyricsProvider(null, handler);

        var candidates = await provider.SearchAsync(Song, default);

        var candidate = Assert.Single(candidates);
        Assert.Equal("26265719", candidate.TrackKey);
        Assert.Equal("起风了", candidate.Title);
        Assert.Equal("买辣椒也用券", candidate.Artist);
        Assert.Equal(TimeSpan.FromSeconds(325), candidate.Duration);
    }

    [Fact]
    public async Task SearchAsync_NoQualifiedMatch_ReturnsEmpty()
    {
        var handler = new LrclibStubHandler(SearchJson);
        using var provider = new LrclibLyricsProvider(null, handler);

        var candidates = await provider.SearchAsync(
            new NowPlayingSong("不存在的歌", "没有这个歌手", TimeSpan.FromSeconds(180)),
            default);

        Assert.Empty(candidates);
    }

    [Fact]
    public async Task SearchAsync_HttpFailure_ReturnsEmptyWithoutThrowing()
    {
        var handler = new LrclibStubHandler();
        handler.Enqueue(System.Net.HttpStatusCode.InternalServerError, "{}");
        using var provider = new LrclibLyricsProvider(null, handler);

        var candidates = await provider.SearchAsync(Song, default);

        Assert.Empty(candidates);
    }

    [Fact]
    public async Task SearchAsync_NetworkError_ReturnsEmptyWithoutThrowing()
    {
        using var provider = new LrclibLyricsProvider(null, LrclibStubHandler.NetworkError());

        var candidates = await provider.SearchAsync(Song, default);

        Assert.Empty(candidates);
    }

    [Fact]
    public async Task SearchAsync_SendsQueryAndUserAgent()
    {
        var handler = new LrclibStubHandler(SearchJson);
        using var provider = new LrclibLyricsProvider(null, handler);

        await provider.SearchAsync(Song, default);

        var request = Assert.Single(handler.Requests);
        Assert.Contains("track_name=", request.RequestUri!.Query);
        Assert.Contains("artist_name=", request.RequestUri!.Query);
        Assert.Contains(request.Headers.UserAgent, agent => agent.ToString().StartsWith("FloatingLyrics"));
    }

    [Fact]
    public async Task FetchAsync_WithSyncedLyrics_ReturnsLinePayloadOnly()
    {
        var handler = new LrclibStubHandler("""
            {"id":26265719,"trackName":"起风了","artistName":"买辣椒也用券","duration":325.0,
             "syncedLyrics":"[00:00.00] 背靠在树枝上","plainLyrics":"plain text"}
            """);
        using var provider = new LrclibLyricsProvider(null, handler);

        var payload = await provider.FetchAsync(
            new LyricsTrackCandidate("26265719", "起风了", "买辣椒也用券", TimeSpan.FromSeconds(325)),
            default);

        Assert.NotNull(payload);
        Assert.Equal("[00:00.00] 背靠在树枝上", payload!.Lrc);
        Assert.Null(payload.TranslationLrc);
        Assert.Null(payload.WordLyrics);
    }

    [Fact]
    public async Task FetchAsync_PlainLyricsOnly_ReturnsNull()
    {
        var handler = new LrclibStubHandler("""
            {"id":26265719,"trackName":"起风了","artistName":"买辣椒也用券","duration":325.0,
             "syncedLyrics":null,"plainLyrics":"plain text without timestamps"}
            """);
        using var provider = new LrclibLyricsProvider(null, handler);

        var payload = await provider.FetchAsync(
            new LyricsTrackCandidate("26265719", "起风了", "买辣椒也用券", TimeSpan.FromSeconds(325)),
            default);

        Assert.Null(payload);
    }

    [Fact]
    public async Task FetchAsync_HttpFailure_ReturnsNull()
    {
        var handler = new LrclibStubHandler();
        handler.Enqueue(System.Net.HttpStatusCode.NotFound, "{}");
        using var provider = new LrclibLyricsProvider(null, handler);

        var payload = await provider.FetchAsync(
            new LyricsTrackCandidate("26265719", "起风了", "买辣椒也用券", TimeSpan.FromSeconds(325)),
            default);

        Assert.Null(payload);
    }

    [Fact]
    public async Task FetchAsync_UnknownTrackKey_ReturnsNull()
    {
        using var provider = new LrclibLyricsProvider();

        var payload = await provider.FetchAsync(
            new LyricsTrackCandidate("not-a-number", "x", "y", TimeSpan.Zero),
            default);

        Assert.Null(payload);
    }

    [Fact]
    public async Task FetchAsync_CachesPayload_ByProviderAndTrackKey()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"floatinglyrics-lrclib-test-{Guid.NewGuid():N}");
        try
        {
            var cache = new LyricCacheStore(directory);
            var handler = new LrclibStubHandler(FetchedJson);
            using var provider = new LrclibLyricsProvider(cache, handler);

            var first = await provider.FetchAsync(Candidate, default);
            var second = await provider.FetchAsync(Candidate, default);

            Assert.NotNull(first);
            Assert.Equal(first!.Lrc, second!.Lrc);
            Assert.Equal(first.WordLyrics, second.WordLyrics);
            // The second fetch must be served from the cache: no more HTTP requests.
            Assert.Single(handler.Requests);
            Assert.True(File.Exists(Path.Combine(directory, "lrclib--26265719--v2.json")));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task FetchAsync_EmptyResult_IsNotCached()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"floatinglyrics-lrclib-test-{Guid.NewGuid():N}");
        try
        {
            var cache = new LyricCacheStore(directory);
            var handler = new LrclibStubHandler();
            handler.Enqueue(System.Net.HttpStatusCode.NotFound, "{}");
            handler.Enqueue(System.Net.HttpStatusCode.NotFound, "{}");
            using var provider = new LrclibLyricsProvider(cache, handler);

            var first = await provider.FetchAsync(Candidate, default);
            var second = await provider.FetchAsync(Candidate, default);

            Assert.Null(first);
            Assert.Null(second);
            // The empty result must not be stored: the second fetch still hits HTTP.
            Assert.Equal(2, handler.Requests.Count);
            Assert.False(File.Exists(Path.Combine(directory, "lrclib--26265719--v2.json")));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
