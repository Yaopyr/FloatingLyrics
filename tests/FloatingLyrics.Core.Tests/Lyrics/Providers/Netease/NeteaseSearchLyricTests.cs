using System.Net;

namespace FloatingLyrics.Core.Lyrics.Providers.Netease;

public class NeteaseSearchLyricTests
{
    [Fact]
    public async Task Search_ParsesNewCloudSearchShape()
    {
        var handler = new StubHandler("""
            {"result":{"songs":[
              {"id":1,"name":"起风了","ar":[{"name":"买辣椒也用券"}],"dt":325000}
            ]}}
            """);
        using var client = new NeteaseClient(handler, TimeSpan.Zero);
        var songs = await client.SearchAsync("起风了 买辣椒也用券", default);
        var s = Assert.Single(songs);
        Assert.Equal(1, s.Id);
        Assert.Equal("买辣椒也用券", s.Artist);
        Assert.Equal(325, s.Duration.TotalSeconds);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("/api/search/get/web", request.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task Search_HandlesOldArtistShape()
    {
        var handler = new StubHandler("""
            {"result":{"songs":[
              {"id":2,"name":"晴天","artists":[{"name":"周杰伦"}],"duration":269000}
            ]}}
            """);
        using var client = new NeteaseClient(handler, TimeSpan.Zero);

        var songs = await client.SearchAsync("晴天 周杰伦", default);

        var s = Assert.Single(songs);
        Assert.Equal(2, s.Id);
        Assert.Equal("晴天", s.Title);
        Assert.Equal("周杰伦", s.Artist);
        Assert.Equal(269, s.Duration.TotalSeconds);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("/api/search/get/web", request.RequestUri!.AbsolutePath);
        Assert.Contains("s=" + Uri.EscapeDataString("晴天 周杰伦"), request.RequestUri!.Query);
        Assert.Contains("type=1", request.RequestUri.Query);
        Assert.Contains("limit=10", request.RequestUri.Query);
        Assert.Contains("offset=0", request.RequestUri.Query);
    }

    [Fact]
    public async Task Search_FallsBackToWeapiWhenPublicSearchHasNoResults()
    {
        var handler = new StubHandler(
            """{"result":{"songs":[]}}""",
            """{"result":{"songs":[{"id":4,"name":"大海","ar":[{"name":"张雨生"}],"dt":281000}]}}""");
        using var client = new NeteaseClient(handler, TimeSpan.Zero);

        var songs = await client.SearchAsync("大海 张雨生", default);

        var s = Assert.Single(songs);
        Assert.Equal(4, s.Id);
        Assert.Equal("张雨生", s.Artist);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(HttpMethod.Get, handler.Requests[0].Method);
        Assert.Equal("/api/search/get/web", handler.Requests[0].RequestUri!.AbsolutePath);
        Assert.Equal(HttpMethod.Post, handler.Requests[1].Method);
        Assert.Equal("/weapi/cloudsearch/get/web", handler.Requests[1].RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task Search_FallsBackToWeapiWhenPublicSearchFails()
    {
        var handler = new StubHandler();
        handler.Enqueue(HttpStatusCode.InternalServerError, "{}", count: 3);
        handler.Enqueue(
            HttpStatusCode.OK,
            """{"result":{"songs":[{"id":5,"name":"大海","ar":[{"name":"张雨生"}],"dt":281000}]}}""");
        using var client = new NeteaseClient(handler, TimeSpan.Zero);

        var songs = await client.SearchAsync("大海 张雨生", default);

        var s = Assert.Single(songs);
        Assert.Equal(5, s.Id);
        Assert.Equal(4, handler.Requests.Count);
        Assert.All(handler.Requests.Take(3), request => Assert.Equal(HttpMethod.Get, request.Method));
        Assert.Equal(HttpMethod.Post, handler.Requests[3].Method);
        Assert.Equal("/weapi/cloudsearch/get/web", handler.Requests[3].RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task Search_EmptyQueryReturnsEmptyWithoutNetwork()
    {
        var handler = new StubHandler();
        using var client = new NeteaseClient(handler, TimeSpan.Zero);

        var songs = await client.SearchAsync("   ", default);

        Assert.Empty(songs);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Search_ReturnsEmptyOnMalformedJson()
    {
        var handler = new StubHandler(
            "{\"result\":",
            "{\"result\":",
            "{\"result\":",
            "{\"result\":",
            "{\"result\":",
            "{\"result\":");
        using var client = new NeteaseClient(handler, TimeSpan.Zero);

        var songs = await client.SearchAsync("起风了", default);

        Assert.Empty(songs);
        Assert.Equal(6, handler.Requests.Count);
    }

    [Fact]
    public async Task Search_ReturnsEmptyOnNetworkError()
    {
        using var client = new NeteaseClient(
            StubHandler.NetworkError(),
            TimeSpan.Zero);

        var songs = await client.SearchAsync("起风了", default);

        Assert.Empty(songs);
    }

    [Fact]
    public async Task GetLyrics_V1ParsesLrcTranslationYrcAndRomalrc_PrefersYtlrc()
    {
        var handler = new StubHandler("""
            {"lrc":{"lyric":"[00:01.00]你好"},
             "tlyric":{"lyric":"[00:01.00]Hello"},
             "ytlrc":{"lyric":"[00:01.00]你好译"},
             "yrc":{"lyric":"[1000,1000](1000,200,0)你(1200,200,0)好"},
             "romalrc":{"lyric":"ni hao"}}
            """);
        using var client = new NeteaseClient(handler, TimeSpan.Zero);

        var payload = await client.GetLyricsAsync(1, default);

        Assert.NotNull(payload);
        Assert.Equal("[00:01.00]你好", payload!.Lrc);
        Assert.Equal("[00:01.00]你好译", payload.TranslationLrc);
        Assert.Contains("(1000,200,0)你", payload.WordLyrics);
        Assert.Equal("ni hao", payload.Romalrc);
        Assert.Equal(WordFormat.Yrc, payload.WordFormat);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("/api/song/lyric/v1", request.RequestUri!.AbsolutePath);
        Assert.Contains("id=1", request.RequestUri!.Query);
        Assert.Contains("yv=-1", request.RequestUri!.Query);
        Assert.Contains("tv=-1", request.RequestUri!.Query);
        Assert.Contains("lv=-1", request.RequestUri!.Query);
    }

    [Fact]
    public async Task GetLyrics_V1Failure_FallsBackToLegacyAndKeepsLrc()
    {
        var handler = new StubHandler();
        handler.Enqueue(HttpStatusCode.InternalServerError, "{}", count: 3);
        handler.Enqueue(HttpStatusCode.OK, """
            {"lrc":{"lyric":"[00:01.00]你好"},
             "tlyric":{"lyric":"[00:01.00]Hello"},
             "yrc":{"lyric":"[1000,1000](1000,200,0)你"}}
            """);
        using var client = new NeteaseClient(handler, TimeSpan.Zero);

        var payload = await client.GetLyricsAsync(1, default);

        Assert.NotNull(payload);
        Assert.Equal("[00:01.00]你好", payload!.Lrc);
        Assert.Equal("[00:01.00]Hello", payload.TranslationLrc);
        Assert.Contains("(1000,200,0)你", payload.WordLyrics);
        Assert.Equal(4, handler.Requests.Count);
        Assert.Equal("/api/song/lyric/v1", handler.Requests[0].RequestUri!.AbsolutePath);
        Assert.Equal("/api/song/lyric", handler.Requests[3].RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task GetLyrics_V1LineOnly_FillsYrcFromLegacy()
    {
        var handler = new StubHandler(
            """{"lrc":{"lyric":"[00:01.00]你好"}}""",
            """{"lrc":{"lyric":""},"yrc":{"lyric":"[1000,1000](1000,200,0)你"}}""");
        using var client = new NeteaseClient(handler, TimeSpan.Zero);

        var payload = await client.GetLyricsAsync(1, default);

        Assert.NotNull(payload);
        Assert.Equal("[00:01.00]你好", payload!.Lrc);
        Assert.Contains("(1000,200,0)你", payload.WordLyrics);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("/api/song/lyric/v1", handler.Requests[0].RequestUri!.AbsolutePath);
        Assert.Equal("/api/song/lyric", handler.Requests[1].RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task GetLyrics_LegacyFailure_StillKeepsV1LineLrc()
    {
        var handler = new StubHandler("""{"lrc":{"lyric":"[00:01.00]你好"}}""");
        handler.Enqueue(HttpStatusCode.InternalServerError, "{}", count: 3);
        using var client = new NeteaseClient(handler, TimeSpan.Zero);

        var payload = await client.GetLyricsAsync(1, default);

        Assert.NotNull(payload);
        Assert.Equal("[00:01.00]你好", payload!.Lrc);
        Assert.Null(payload.WordLyrics);
        Assert.Equal(4, handler.Requests.Count);
    }

    [Fact]
    public async Task GetLyrics_RetriesThreeTimesOn500()
    {
        var handler = new StubHandler();
        handler.Enqueue(HttpStatusCode.InternalServerError, "{}", count: 3);
        handler.Enqueue(HttpStatusCode.InternalServerError, "{}", count: 3);
        using var client = new NeteaseClient(handler, TimeSpan.Zero);

        var payload = await client.GetLyricsAsync(1, default);

        Assert.Null(payload);
        Assert.Equal(6, handler.Requests.Count);
    }

    [Fact]
    public async Task GetLyrics_RetriesThreeTimesOn429()
    {
        var handler = new StubHandler();
        handler.Enqueue(HttpStatusCode.TooManyRequests, "{}", count: 3);
        handler.Enqueue(HttpStatusCode.TooManyRequests, "{}", count: 3);
        using var client = new NeteaseClient(handler, TimeSpan.Zero);

        var payload = await client.GetLyricsAsync(1, default);

        Assert.Null(payload);
        Assert.Equal(6, handler.Requests.Count);
    }

    [Fact]
    public async Task GetLyrics_ReturnsNullWhenNoLyric()
    {
        var handler = new StubHandler(
            """{"code":200,"nolyric":true}""",
            """{"code":200,"nolyric":true}""");
        using var client = new NeteaseClient(handler, TimeSpan.Zero);

        var payload = await client.GetLyricsAsync(1, default);

        Assert.Null(payload);
    }

    [Fact]
    public async Task GetLyrics_ReturnsNullOnNetworkError()
    {
        using var client = new NeteaseClient(
            StubHandler.NetworkError(),
            TimeSpan.Zero);

        var payload = await client.GetLyricsAsync(1, default);

        Assert.Null(payload);
    }

    [Fact]
    public async Task LyricCache_HitAvoidsSecondRequest()
    {
        var directory = CreateTempDirectory();
        try
        {
            var handler = new StubHandler("""
                {"lrc":{"lyric":"[00:01.00]你好"},
                 "tlyric":{"lyric":"[00:01.00]Hello"},
                 "yrc":{"lyric":"[1000,1000](1000,200,0)你"}}
                """);
            var cache = new LyricCacheStore(directory);
            using var client = new NeteaseClient(
                handler,
                TimeSpan.Zero,
                lyricCache: cache);

            var first = await client.GetLyricsAsync(1, default);
            var second = await client.GetLyricsAsync(1, default);

            Assert.NotNull(first);
            Assert.Equal(first, second);
            Assert.Single(handler.Requests);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string CreateTempDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "fl-task13-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }
}
