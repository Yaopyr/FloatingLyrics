using System.Text;
using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Lyrics.Arbitration;
using FloatingLyrics.Core.Lyrics.Providers.Local;
using FloatingLyrics.Core.Matching;

namespace FloatingLyrics.Core.Tests.Lyrics.Providers.Local;

public sealed class LocalLyricsProviderTests : IDisposable
{
    private static readonly NowPlayingSong Song =
        new("起风了", "买辣椒也用券", TimeSpan.FromSeconds(325));

    private const string PlainLrc = """
        [00:00.00] 背靠在树枝上
        [00:04.00] 雨滴穿过屋檐
        """;

    private const string SampleYrc = """
        [25580,3200](25580,360,0)背(25940,360,0)靠(26300,290,0)在(26590,670,0)树(27260,380,0)枝(27640,1140,0)上
        [29760,5110](29760,430,0)蜻(30190,360,0)蜓(30550,360,0)落(30910,1000,0)在(31910,340,0)露(32250,380,0)水(32630,340,0)旁
        """;

    private const string PlainKrc = """
        [ti:起风了]
        [ar:买辣椒也用券]
        [1000,2000]<0,500,0>背<500,500,0>靠
        """;

    // Real recorded snapshot from lyrics.kugou.com: base64(krc1 + XOR body, zlib).
    private const string EncryptedKrc = """
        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
        """;

    private readonly string _directory;

    public LocalLyricsProviderTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"fl-t16-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, true);
        }
        catch (Exception)
        {
            // Best-effort cleanup; leftover temp dirs are harmless.
        }
    }

    private void WriteFile(string name, string content) =>
        File.WriteAllText(Path.Combine(_directory, name), content, Encoding.UTF8);

    private LocalLyricsProvider Provider() => new(_directory);

    [Fact]
    public void Metadata_MatchesContract()
    {
        var provider = Provider();

        Assert.Equal("local", provider.Id);
        Assert.Equal("本地歌词", provider.DisplayName);
        Assert.Equal(
            LyricsCapabilities.LineTimed | LyricsCapabilities.WordTimed | LyricsCapabilities.Local,
            provider.Capabilities);
    }

    [Fact]
    public async Task SearchAsync_ExactTitleArtist_ReturnsCandidate()
    {
        WriteFile("起风了 - 买辣椒也用券.lrc", PlainLrc);

        var candidates = await Provider().SearchAsync(Song, default);

        var candidate = Assert.Single(candidates);
        Assert.Equal("起风了", candidate.Title);
        Assert.Equal("买辣椒也用券", candidate.Artist);
        Assert.EndsWith("起风了 - 买辣椒也用券.lrc", candidate.TrackKey);
    }

    [Fact]
    public async Task SearchAsync_TitleOnlyFile_Matches()
    {
        WriteFile("起风了.lrc", PlainLrc);

        var candidates = await Provider().SearchAsync(Song, default);

        Assert.Single(candidates);
    }

    [Theory]
    [InlineData("起风了 – 买辣椒也用券.lrc")]
    [InlineData("起风了 — 买辣椒也用券.lrc")]
    [InlineData("起风了_买辣椒也用券.lrc")]
    [InlineData(" 起风了   -   买辣椒也用券 .lrc ")]
    public async Task SearchAsync_NormalizesSeparatorsAndWhitespace(string fileName)
    {
        WriteFile(fileName, PlainLrc);

        var candidates = await Provider().SearchAsync(Song, default);

        Assert.Single(candidates);
    }

    [Fact]
    public async Task SearchAsync_NormalizesCase()
    {
        WriteFile("Hello - World.lrc", PlainLrc);
        var song = new NowPlayingSong("hello", "world", TimeSpan.FromSeconds(180));

        var candidates = await Provider().SearchAsync(song, default);

        Assert.Single(candidates);
    }

    [Fact]
    public async Task SearchAsync_WordTimedFile_OutranksPlainLrcOnEqualMatch()
    {
        WriteFile("起风了 - 买辣椒也用券.lrc", PlainLrc);
        WriteFile("起风了 - 买辣椒也用券.yrc", SampleYrc);

        var candidates = await Provider().SearchAsync(Song, default);

        Assert.EndsWith(".yrc", candidates[0].TrackKey);
    }

    [Fact]
    public async Task FetchAsync_PlainLrc_ReturnsLinePayload()
    {
        WriteFile("起风了 - 买辣椒也用券.lrc", PlainLrc);
        var candidate = (await Provider().SearchAsync(Song, default))[0];

        var payload = await Provider().FetchAsync(candidate, default);

        Assert.NotNull(payload);
        Assert.Contains("背靠在树枝上", payload!.Lrc!);
        Assert.Null(payload.WordLyrics);
    }

    [Fact]
    public async Task FetchAsync_Yrc_ReturnsWordPayloadWithDerivedLrc()
    {
        WriteFile("起风了 - 买辣椒也用券.yrc", SampleYrc);
        var candidate = (await Provider().SearchAsync(Song, default))[0];

        var payload = await Provider().FetchAsync(candidate, default);

        Assert.NotNull(payload);
        Assert.Equal(WordFormat.Yrc, payload.WordFormat);
        Assert.Equal(SampleYrc.Trim(), payload!.WordLyrics!.Trim());
        Assert.NotNull(payload.Lrc);
        Assert.Contains("背靠在树枝上", payload.Lrc!);
    }

    [Fact]
    public async Task FetchAsync_PlaintextKrc_ReturnsWordPayload()
    {
        WriteFile("起风了 - 买辣椒也用券.krc", PlainKrc);
        var candidate = (await Provider().SearchAsync(Song, default))[0];

        var payload = await Provider().FetchAsync(candidate, default);

        Assert.NotNull(payload);
        Assert.Equal(WordFormat.Krc, payload.WordFormat);
        Assert.NotNull(payload.WordLyrics);
        Assert.Contains("[1000,2000]", payload.WordLyrics!);
        Assert.NotNull(payload.Lrc);
    }

    [Fact]
    public async Task FetchAsync_EncryptedKrc_DecodesAndReturnsWordPayload()
    {
        WriteFile("起风了 - 买辣椒也用券.krc", EncryptedKrc);
        var candidate = (await Provider().SearchAsync(Song, default))[0];

        var payload = await Provider().FetchAsync(candidate, default);

        Assert.NotNull(payload);
        Assert.Equal(WordFormat.Krc, payload.WordFormat);
        Assert.NotNull(payload.WordLyrics);
        Assert.Contains("[ti:", payload.WordLyrics!);
    }

    [Fact]
    public async Task SearchAsync_MissingDirectory_ReturnsEmpty()
    {
        var provider = new LocalLyricsProvider(Path.Combine(_directory, "does-not-exist"));

        var candidates = await provider.SearchAsync(Song, default);

        Assert.Empty(candidates);
    }

    [Fact]
    public async Task SearchAsync_EmptyDirectory_ReturnsEmpty()
    {
        var candidates = await Provider().SearchAsync(Song, default);

        Assert.Empty(candidates);
    }

    [Fact]
    public async Task FetchAsync_CorruptedYrc_ReturnsNull()
    {
        WriteFile("起风了 - 买辣椒也用券.yrc", "not a valid yrc document [bad line");
        var candidate = (await Provider().SearchAsync(Song, default))[0];

        var payload = await Provider().FetchAsync(candidate, default);

        Assert.Null(payload);
    }

    [Fact]
    public async Task FetchAsync_CorruptedKrc_ReturnsNull()
    {
        WriteFile("起风了 - 买辣椒也用券.krc", "!!!not-base64-and-not-plaintext!!!");
        var candidate = (await Provider().SearchAsync(Song, default))[0];

        var payload = await Provider().FetchAsync(candidate, default);

        Assert.Null(payload);
    }

    [Fact]
    public async Task FetchAsync_ReadsFileFresh_EveryTimeWithoutCache()
    {
        WriteFile("起风了.lrc", "[00:00.00] 第一版");
        var provider = Provider();
        var candidate = (await provider.SearchAsync(Song, default))[0];

        var first = await provider.FetchAsync(candidate, default);
        WriteFile("起风了.lrc", "[00:00.00] 第二版");
        var second = await provider.FetchAsync(candidate, default);

        Assert.Contains("第一版", first!.Lrc!);
        Assert.Contains("第二版", second!.Lrc!);
    }

    [Fact]
    public async Task Resolver_LocalSourceFirst_IsAdoptedAsBaseline()
    {
        WriteFile("起风了 - 买辣椒也用券.lrc", PlainLrc);
        var local = Provider();
        var network = new StubLyricsProvider("network", PlainLrc);

        var resolver = new LyricsResolver([local, network]);
        var result = await resolver.ResolveAsync(Song, default);

        Assert.True(result.Found);
        Assert.Equal("local", result.ProviderId);
        Assert.Contains("背靠在树枝上", result.Payload!.Lrc!);
    }

    [Fact]
    public async Task Resolver_LocalWordLyrics_AreAdoptedDirectly()
    {
        WriteFile("起风了 - 买辣椒也用券.yrc", SampleYrc);
        var local = Provider();
        var network = new StubLyricsProvider("network", PlainLrc);

        var resolver = new LyricsResolver([local, network]);
        var result = await resolver.ResolveAsync(Song, default);

        Assert.True(result.Found);
        Assert.Equal("local", result.ProviderId);
        Assert.Equal(LyricGranularity.WordTimed, result.Level);
        Assert.NotNull(result.Payload!.WordLyrics);
    }

    private sealed class StubLyricsProvider : ILyricsProvider
    {
        private readonly string _payloadLrc;

        public StubLyricsProvider(string id, string payloadLrc)
        {
            Id = id;
            _payloadLrc = payloadLrc;
        }

        public string Id { get; }

        public string DisplayName => Id;

        public LyricsCapabilities Capabilities => LyricsCapabilities.LineTimed;

        public Task<IReadOnlyList<LyricsTrackCandidate>> SearchAsync(
            NowPlayingSong song,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<LyricsTrackCandidate>>(
                [new LyricsTrackCandidate(Id, song.Title, song.Artist, song.Duration)]);

        public Task<LyricPayload?> FetchAsync(
            LyricsTrackCandidate track,
            CancellationToken cancellationToken) =>
            Task.FromResult<LyricPayload?>(new LyricPayload(_payloadLrc, null, null, WordFormat.Yrc));
    }
}
