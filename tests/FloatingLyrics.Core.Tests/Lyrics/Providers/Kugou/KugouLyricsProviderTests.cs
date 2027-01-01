using System.Net;
using FloatingLyrics.Core.Matching;

namespace FloatingLyrics.Core.Lyrics.Providers.Kugou;

public class KugouLyricsProviderTests
{
    private static readonly NowPlayingSong Song = new("晴天", "周杰伦", TimeSpan.FromMilliseconds(116000));

    private const string SearchJson = """
{
  "status":200,"info":"OK","errcode":200,"errmsg":"OK","keyword":"晴天 周杰伦",
  "candidates":[
    {"id":"699230137","accesskey":"698A8B7D24A1FA72C473FB0D0ABA7DE9","singer":"周杰伦","song":"晴天","duration":116000,"score":60},
    {"id":"409327927","accesskey":"E75166E50394307474BDD5B1007A2E56","singer":"周杰伦","song":"晴天","duration":118047,"score":50}
  ]
}
""";

    private const string RealKrcBase64 = """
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
""";

    private const string RealLrcBase64 = """
W3RpOuaZtOWkqSAoREog6Zi/6Iul54mIKV0NClthcjrlkajmnbDkvKbjgIFESumYv+iLpV0NClthbDpdDQpbYnk6a3Jj6L2scXJj5bel5YW3XQ0KW29mZnNldDowXQ0KWzAwOjAxLjI3XeS4uuS9oOe/mOivvueahOmCo+S4gOWkqQ0KWzAwOjAyLjY3XeiKseiQveeahOmCo+S4gOWkqQ0KWzAwOjA0LjkxXeaVmeWupOeahOmCo+S4gOmXtA0KWzAwOjA2LjY4XeaIkeaAjuS5iOeci+S4jeingQ0KWzAwOjA4LjQ3Xea2iOWkseeahOS4i+mbqOWkqQ0KWzAwOjEwLjI3XeaIkeWlveaDs+WGjea3i+S4gOmBjQ0KWzAwOjE0LjM3XeayoeaDs+WIsOWkseWOu+eahOWLh+awlOaIkei/mOeVmeedgA0KWzAwOjIxLjEzXeWlveaDs+WGjemXruS4gOmBjQ0KWzAwOjIyLjgyXeS9oOS8muetieW+hei/mOaYr+emu+W8gA0KWzAwOjI5Ljc2XeWIrumjjui/meWkqeaIkeivlei/h+aPoeedgOS9oOaJiw0KWzAwOjM1LjU5XeS9huWBj+WBj+mbqOa4kOa4kA0KWzAwOjM5LjA3XeWkp+WIsOaIkeeci+S9oOS4jeingQ0KWzAwOjQ0LjAwXei/mOimgeWkmuS5heaIkeaJjeiDveWcqOS9oOi6q+i+uQ0KWzAwOjUwLjU4XeetieWIsOaUvuaZtOeahOmCo+WkqQ0KWzAwOjUzLjg1XeS5n+iuuOaIkeS8muavlOi+g+WlveS4gOeCuQ0KWzAwOjU4LjMyXeS7juWJjeS7juWJjeacieS4quS6uueIseS9oOW+iOS5hQ0KWzAxOjA0LjQzXeS9huWBj+WBj+mjjua4kOa4kA0KWzAxOjA3LjU1XeaKiui3neemu+WQueW+l+Wlvei/nA0KWzAxOjEyLjUwXeWlveS4jeWuueaYk+WPiOiDveWGjeWkmueIseS4gOWkqQ0KWzAxOjE5LjMxXeS9huaVheS6i+eahOacgOWQjg0KWzAxOjIxLjgyXeS9oOWlveWDj+i/mOaYr+ivtOS6huaLnOaLnA0KWzAxOjI2LjYxXeWIrumjjui/meWkqeaIkeivlei/h+aPoeedgOS9oOaJiw0KWzAxOjI5Ljg1XeS9huWBj+WBj+mbqOa4kOa4kA0KWzAxOjMxLjYyXeWkp+WIsOaIkeeci+S9oOS4jeingQ0KWzAxOjMzLjQ5Xei/mOimgeWkmuS5heaIkeaJjeiDveWkn+WcqOS9oOi6q+i+uQ0KWzAxOjM3LjM2XeetieWIsOaUvuaZtOmCo+WkqQ0KWzAxOjM4Ljk4XeS5n+iuuOaIkeS8muavlOi+g+WlveS4gOeCuQ0KWzAxOjQwLjk3XeS7juWJjeS7juWJjeacieS4quS6uueIseS9oOW+iOS5hQ0KWzAxOjQzLjk0XeS9huWBj+WBj+mbqOa4kOa4kA0KWzAxOjQ1LjY5XeaKiui3neemu+WQueW+l+Wlvei/nA0KWzAxOjQ3LjUwXeWlveS4jeWuueaYk+WPiOiDveWGjeWkmueIseS4gOWkqQ0KWzAxOjUxLjA2XeS9huaVheS6i+eahOacgOWQjg0KWzAxOjUyLjQ1XeS9oOWlveWDj+i/mOaYr+ivtOS6huaLnA0K
""";

    private static string KrcEnvelope(string content) =>
        $"{{\"status\":200,\"info\":\"OK\",\"error_code\":0,\"fmt\":\"krc\",\"content\":\"{content}\"}}";

    private static string LrcEnvelope(string content) =>
        $"{{\"status\":200,\"info\":\"OK\",\"error_code\":0,\"fmt\":\"lrc\",\"content\":\"{content}\"}}";

    [Fact]
    public void Metadata_MatchesContract()
    {
        using var provider = new KugouLyricsProvider();

        Assert.Equal("kugou", provider.Id);
        Assert.Equal("酷狗音乐", provider.DisplayName);
        Assert.Equal(LyricsCapabilities.LineTimed | LyricsCapabilities.WordTimed, provider.Capabilities);
    }

    [Fact]
    public async Task SearchAsync_MatchesQualifiedCandidate_ReturnsTrackKey()
    {
        var handler = new KugouStubHandler(SearchJson);
        using var provider = new KugouLyricsProvider(handler: handler);

        var candidates = await provider.SearchAsync(Song, default);

        var candidate = Assert.Single(candidates);
        Assert.Equal("699230137|698A8B7D24A1FA72C473FB0D0ABA7DE9", candidate.TrackKey);
        Assert.Equal("晴天", candidate.Title);
        Assert.Equal("周杰伦", candidate.Artist);
        Assert.Equal(TimeSpan.FromMilliseconds(116000), candidate.Duration);
    }

    [Fact]
    public async Task SearchAsync_NoQualifiedMatch_ReturnsEmpty()
    {
        var handler = new KugouStubHandler(SearchJson);
        using var provider = new KugouLyricsProvider(handler: handler);

        var candidates = await provider.SearchAsync(
            new NowPlayingSong("不存在的歌", "没有这个歌手", TimeSpan.FromSeconds(180)),
            default);

        Assert.Empty(candidates);
    }

    [Fact]
    public async Task SearchAsync_HttpFailure_ReturnsEmptyWithoutThrowing()
    {
        var handler = new KugouStubHandler();
        handler.Enqueue(HttpStatusCode.InternalServerError, "{}");
        using var provider = new KugouLyricsProvider(handler: handler);

        var candidates = await provider.SearchAsync(Song, default);

        Assert.Empty(candidates);
    }

    [Fact]
    public async Task SearchAsync_NetworkError_ReturnsEmptyWithoutThrowing()
    {
        using var provider = new KugouLyricsProvider(handler: KugouStubHandler.NetworkError());

        var candidates = await provider.SearchAsync(Song, default);

        Assert.Empty(candidates);
    }

    [Fact]
    public async Task SearchAsync_MissingCandidates_ReturnsEmpty()
    {
        var handler = new KugouStubHandler("{\"status\":200,\"candidates\":[]}");
        using var provider = new KugouLyricsProvider(handler: handler);

        Assert.Empty(await provider.SearchAsync(Song, default));
    }

    [Fact]
    public async Task SearchAsync_SendsKeyword_UaAndReferer()
    {
        var handler = new KugouStubHandler(SearchJson);
        using var provider = new KugouLyricsProvider(handler: handler);

        await provider.SearchAsync(Song, default);

        var request = Assert.Single(handler.Requests);
        Assert.Contains("keyword=", request.RequestUri!.Query);
        Assert.Contains("ver=1", request.RequestUri.Query);
        Assert.Contains("client=pc", request.RequestUri.Query);
        Assert.Contains(request.Headers.UserAgent, agent => agent.ToString().Contains("iPhone"));
        request.Headers.TryGetValues("Referer", out var referer);
        Assert.Equal("https://www.kugou.com/", referer?.FirstOrDefault());
    }

    [Fact]
    public async Task FetchAsync_KrcAndLrc_ReturnsWordPayloadWithLineLevel()
    {
        var handler = new KugouStubHandler(KrcEnvelope(RealKrcBase64), LrcEnvelope(RealLrcBase64));
        using var provider = new KugouLyricsProvider(handler: handler);

        var payload = await provider.FetchAsync(Candidate(), default);

        Assert.NotNull(payload);
        Assert.Equal(WordFormat.Krc, payload!.WordFormat);
        Assert.Null(payload.TranslationLrc);
        Assert.Contains("[00:01.27]为你翘课的那一天", payload.Lrc);
        Assert.Contains("[1277,1914]<0,230,0>为", payload.WordLyrics);
    }

    [Fact]
    public async Task FetchAsync_KrcDecodeFails_KeepsLineLevelLrc()
    {
        var handler = new KugouStubHandler(KrcEnvelope("!!!not-base64!!!"), LrcEnvelope(RealLrcBase64));
        using var provider = new KugouLyricsProvider(handler: handler);

        var payload = await provider.FetchAsync(Candidate(), default);

        Assert.NotNull(payload);
        Assert.Null(payload!.WordLyrics);
        Assert.Contains("[00:01.27]为你翘课的那一天", payload.Lrc);
    }

    [Fact]
    public async Task FetchAsync_KrcMissingContent_FallsBackToLrcOnly()
    {
        var handler = new KugouStubHandler(KrcEnvelope(""), LrcEnvelope(RealLrcBase64));
        using var provider = new KugouLyricsProvider(handler: handler);

        var payload = await provider.FetchAsync(Candidate(), default);

        Assert.NotNull(payload);
        Assert.Null(payload!.WordLyrics);
        Assert.Contains("[00:01.27]为你翘课的那一天", payload.Lrc);
    }

    [Fact]
    public async Task FetchAsync_BothEmpty_ReturnsNull()
    {
        var handler = new KugouStubHandler(KrcEnvelope(""), LrcEnvelope(""));
        using var provider = new KugouLyricsProvider(handler: handler);

        Assert.Null(await provider.FetchAsync(Candidate(), default));
    }

    [Fact]
    public async Task FetchAsync_HttpFailure_ReturnsNull()
    {
        var handler = new KugouStubHandler();
        handler.Enqueue(HttpStatusCode.NotFound, "{}");
        handler.Enqueue(HttpStatusCode.NotFound, "{}");
        using var provider = new KugouLyricsProvider(handler: handler);

        Assert.Null(await provider.FetchAsync(Candidate(), default));
    }

    [Fact]
    public async Task FetchAsync_UnknownTrackKey_ReturnsNull()
    {
        using var provider = new KugouLyricsProvider();

        var payload = await provider.FetchAsync(
            new LyricsTrackCandidate("not-a-valid-key", "x", "y", TimeSpan.Zero),
            default);

        Assert.Null(payload);
    }

    [Fact]
    public async Task FetchAsync_CachesPayload_ByProviderAndTrackKey()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"floatinglyrics-kugou-test-{Guid.NewGuid():N}");
        var cache = new LyricCacheStore(directory);
        var handler = new KugouStubHandler(KrcEnvelope(RealKrcBase64), LrcEnvelope(RealLrcBase64));
        using var provider = new KugouLyricsProvider(cache, handler);

        var first = await provider.FetchAsync(Candidate(), default);
        var second = await provider.FetchAsync(Candidate(), default);

        Assert.NotNull(first);
        Assert.Equal(first!.Lrc, second!.Lrc);
        Assert.Equal(first.WordLyrics, second.WordLyrics);
        // The second fetch must be served from the cache: no more HTTP requests.
        Assert.Equal(2, handler.Requests.Count);
    }

    private static LyricsTrackCandidate Candidate() =>
        new("699230137|698A8B7D24A1FA72C473FB0D0ABA7DE9", "晴天", "周杰伦", TimeSpan.FromMilliseconds(116000));
}
