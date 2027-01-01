using System.Collections.Concurrent;
using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Lyrics.Arbitration;
using FloatingLyrics.Core.Matching;

namespace FloatingLyrics.Core.Lyrics.Arbitration;

public class LyricsResolverTests
{
    private static readonly NowPlayingSong Song = new("起风了", "买辣椒也用券", TimeSpan.FromSeconds(325));

    [Fact]
    public async Task FirstQualifiedLineProvider_WinsBySourceOrder()
    {
        var providerA = FakeProvider.LineOnly("a", LrcPayload("背靠在树枝上", "雨滴穿过屋檐"));
        var providerB = FakeProvider.LineOnly("b", LrcPayload("另一段歌词", "别的内容"));

        var resolver = new LyricsResolver([providerA, providerB]);
        var result = await resolver.ResolveAsync(Song, default);

        Assert.True(result.Found);
        Assert.Equal("a", result.ProviderId);
        Assert.Equal(LyricGranularity.LineTimed, result.Level);
    }

    [Fact]
    public async Task BaselineCarryingWordLyrics_IsAdoptedDirectly()
    {
        var payload = new LyricPayload(
            LrcPayload("背靠在树枝上", "雨滴穿过屋檐").Lrc,
            null,
            YrcPayload("背靠在树枝上", "雨滴穿过屋檐").WordLyrics,
            WordFormat.Yrc);
        var providerA = FakeProvider.WithPayload("a", payload);

        var resolver = new LyricsResolver([providerA]);
        var result = await resolver.ResolveAsync(Song, default);

        Assert.True(result.Found);
        Assert.Equal("a", result.ProviderId);
        Assert.Equal(LyricGranularity.WordTimed, result.Level);
    }

    [Fact]
    public async Task MatchingWordCandidate_PassesCheck_UpgradesBaseline()
    {
        var baseline = FakeProvider.LineOnly("a", LrcPayload("背靠在树枝上", "雨滴穿过屋檐", "风吹过街巷", "夜色渐深沉"));
        var wordSource = FakeProvider.WordOnly("b", YrcPayload("背靠在树枝上", "雨滴穿过屋檐", "风吹过街巷", "夜色渐深沉"));

        var resolver = new LyricsResolver([baseline, wordSource]);
        var result = await resolver.ResolveAsync(Song, default);

        Assert.True(result.Found);
        Assert.Equal("b", result.ProviderId);
        Assert.Equal(LyricGranularity.WordTimed, result.Level);
    }

    [Fact]
    public async Task MismatchedWordCandidate_FailsCheck_KeepsLineBaseline()
    {
        var baseline = FakeProvider.LineOnly("a", LrcPayload("背靠在树枝上", "雨滴穿过屋檐", "风吹过街巷", "夜色渐深沉"));
        var unrelated = FakeProvider.WordOnly("b", YrcPayload("星际穿越到银河", "量子跃迁穿越黑洞", "曲率引擎在轰鸣", "跃迁进入了虫洞"));

        var resolver = new LyricsResolver([baseline, unrelated]);
        var result = await resolver.ResolveAsync(Song, default);

        Assert.True(result.Found);
        Assert.Equal("a", result.ProviderId);
        Assert.Equal(LyricGranularity.LineTimed, result.Level);
        Assert.Contains(result.Notes, note => note.ProviderId == "b" && note.Reason.Contains("rejected"));
    }

    [Fact]
    public async Task NoLineBaseline_AdoptsFirstQualifiedWordOnlyCandidate()
    {
        var first = FakeProvider.WordOnly("a", YrcPayload("背靠在树枝上", "雨滴穿过屋檐"));
        var second = FakeProvider.WordOnly("b", YrcPayload("另一段逐字", "别的内容"));

        var resolver = new LyricsResolver([first, second]);
        var result = await resolver.ResolveAsync(Song, default);

        Assert.True(result.Found);
        Assert.Equal("a", result.ProviderId);
        Assert.Equal(LyricGranularity.WordTimed, result.Level);
    }

    [Fact]
    public async Task ProviderThrowing_Isolated_OtherSourcesStillUsed()
    {
        var broken = FakeProvider.Throwing("a");
        var healthy = FakeProvider.LineOnly("b", LrcPayload("背靠在树枝上", "雨滴穿过屋檐"));

        var resolver = new LyricsResolver([broken, healthy]);
        var result = await resolver.ResolveAsync(Song, default);

        Assert.True(result.Found);
        Assert.Equal("b", result.ProviderId);
        Assert.Contains(result.Notes, note => note.ProviderId == "a");
    }

    [Fact]
    public async Task ProviderTimingOut_Isolated_OtherSourcesStillUsed()
    {
        var slow = FakeProvider.Delayed("a", delay: TimeSpan.FromSeconds(2));
        var healthy = FakeProvider.LineOnly("b", LrcPayload("背靠在树枝上", "雨滴穿过屋檐"));

        var resolver = new LyricsResolver(
            [slow, healthy],
            perSourceTimeout: TimeSpan.FromMilliseconds(50),
            totalBudget: TimeSpan.FromSeconds(2));
        var result = await resolver.ResolveAsync(Song, default);

        Assert.True(result.Found);
        Assert.Equal("b", result.ProviderId);
        Assert.Contains(result.Notes, note => note.ProviderId == "a" && note.Reason.Contains("timed out"));
    }

    [Fact]
    public async Task LocalSource_IsNotCancelledByTimeoutOrBudget()
    {
        var local = FakeProvider.Delayed("local", delay: TimeSpan.FromSeconds(1), local: true);

        var resolver = new LyricsResolver(
            [local],
            perSourceTimeout: TimeSpan.FromMilliseconds(50),
            totalBudget: TimeSpan.FromMilliseconds(100));
        var result = await resolver.ResolveAsync(Song, default);

        Assert.True(result.Found);
        Assert.Equal("local", result.ProviderId);
        Assert.DoesNotContain(result.Notes, note => note.ProviderId == "local");
    }

    [Fact]
    public async Task TotalBudget_CompletesAndUsesAlreadyFinishedSources()
    {
        var slow = FakeProvider.Delayed("a", delay: TimeSpan.FromSeconds(2));
        var healthy = FakeProvider.LineOnly("b", LrcPayload("背靠在树枝上", "雨滴穿过屋檐"));

        var resolver = new LyricsResolver(
            [slow, healthy],
            perSourceTimeout: TimeSpan.FromSeconds(5),
            totalBudget: TimeSpan.FromMilliseconds(100));
        var result = await resolver.ResolveAsync(Song, default);

        Assert.True(result.Found);
        Assert.Equal("b", result.ProviderId);
    }

    [Fact]
    public async Task AllEnabledProvidersAreSearchedConcurrently()
    {
        var started = new ConcurrentQueue<string>();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var providerA = new FakeProvider(
            "a",
            (_, ct) => RecordAndWait(started, "a", gate, ct),
            (_, _) => Task.FromResult<LyricPayload?>(LrcPayload("背靠在树枝上", "雨滴穿过屋檐")));
        var providerB = new FakeProvider(
            "b",
            (_, ct) => RecordAndWait(started, "b", gate, ct),
            (_, _) => Task.FromResult<LyricPayload?>(LrcPayload("风吹过街巷", "夜色渐深沉")));

        var resolver = new LyricsResolver(
            [providerA, providerB],
            perSourceTimeout: TimeSpan.FromSeconds(5),
            totalBudget: TimeSpan.FromSeconds(10));
        var resolveTask = resolver.ResolveAsync(Song, default);

        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (started.Count < 2 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        Assert.Equal(2, started.Count);
        gate.SetResult();
        var result = await resolveTask;
        Assert.True(result.Found);
    }

    [Fact]
    public async Task NoQualifiedSource_ReportsNotFoundWithNotes()
    {
        var empty = FakeProvider.Empty("a");

        var resolver = new LyricsResolver([empty]);
        var result = await resolver.ResolveAsync(Song, default);

        Assert.False(result.Found);
        Assert.Equal(LyricGranularity.None, result.Level);
        Assert.NotEmpty(result.Notes);
    }

    [Fact]
    public async Task ExternalCancellation_Propagates()
    {
        var provider = new FakeProvider(
            "a",
            (_, ct) => ct.IsCancellationRequested
                ? throw new OperationCanceledException(ct)
                : Task.FromResult<IReadOnlyList<LyricsTrackCandidate>>([]),
            (_, _) => Task.FromResult<LyricPayload?>(null));
        var resolver = new LyricsResolver([provider]);
        var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => resolver.ResolveAsync(Song, cancellation.Token));
    }

    [Fact]
    public void InvalidateCachedMatch_ForwardsToEveryProvider()
    {
        var providerA = new FakeProvider("a", EmptySearch, (_, _) => Task.FromResult<LyricPayload?>(null));
        var providerB = new FakeProvider("b", EmptySearch, (_, _) => Task.FromResult<LyricPayload?>(null));

        var resolver = new LyricsResolver([providerA, providerB]);
        resolver.InvalidateCachedMatch(Song);

        Assert.Equal(1, providerA.InvalidateCalls);
        Assert.Equal(1, providerB.InvalidateCalls);
    }

    private static Task<IReadOnlyList<LyricsTrackCandidate>> EmptySearch(NowPlayingSong song, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<LyricsTrackCandidate>>([]);

    private static Task<IReadOnlyList<LyricsTrackCandidate>> RecordAndWait(
        ConcurrentQueue<string> started,
        string id,
        TaskCompletionSource gate,
        CancellationToken ct)
    {
        started.Enqueue(id);
        return gate.Task.ContinueWith(
            _ => (IReadOnlyList<LyricsTrackCandidate>)new[] { Candidate(id) },
            TaskContinuationOptions.OnlyOnRanToCompletion);
    }

    private static LyricsTrackCandidate Candidate(string id) =>
        new(id, "起风了", "买辣椒也用券", TimeSpan.FromSeconds(325));

    private static LyricPayload LrcPayload(params string[] lines)
    {
        var lrc = string.Join("\n", lines.Select((text, i) => $"[00:{i * 4:00}.00] {text}"));
        return new LyricPayload(lrc, null, null, WordFormat.Yrc);
    }

    private static LyricPayload YrcPayload(params string[] lines)
    {
        var yrc = string.Join("\n", lines.Select((text, i) =>
        {
            var start = i * 4000;
            return $"[{start},4000](0,4000,0){text}";
        }));
        return new LyricPayload(null, null, yrc, WordFormat.Yrc);
    }

    private static LyricPayload KrcPayload(params string[] lines)
    {
        var krc = string.Join("\n", lines.Select((text, i) =>
        {
            var start = i * 4000;
            var units = string.Concat(text.Select((ch, j) => $"<{j * 500},500,0>{ch}"));
            return $"[{start},4000]{units}";
        }));
        return new LyricPayload(null, null, krc, WordFormat.Krc);
    }

    [Fact]
    public async Task MatchingKrcWordCandidate_PassesCheck_UpgradesBaseline()
    {
        var baseline = FakeProvider.LineOnly("a", LrcPayload("背靠在树枝上", "雨滴穿过屋檐", "风吹过街巷", "夜色渐深沉"));
        var kugou = FakeProvider.WordOnly("b", KrcPayload("背靠在树枝上", "雨滴穿过屋檐", "风吹过街巷", "夜色渐深沉"));

        var resolver = new LyricsResolver([baseline, kugou]);
        var result = await resolver.ResolveAsync(Song, default);

        Assert.True(result.Found);
        Assert.Equal("b", result.ProviderId);
        Assert.Equal(LyricGranularity.WordTimed, result.Level);
    }

    [Fact]
    public async Task MismatchedKrcWordCandidate_FailsCheck_KeepsLineBaseline()
    {
        var baseline = FakeProvider.LineOnly("a", LrcPayload("背靠在树枝上", "雨滴穿过屋檐", "风吹过街巷", "夜色渐深沉"));
        var unrelated = FakeProvider.WordOnly("b", KrcPayload("星际穿越到银河", "量子跃迁穿越黑洞", "曲率引擎在轰鸣", "跃迁进入了虫洞"));

        var resolver = new LyricsResolver([baseline, unrelated]);
        var result = await resolver.ResolveAsync(Song, default);

        Assert.True(result.Found);
        Assert.Equal("a", result.ProviderId);
        Assert.Equal(LyricGranularity.LineTimed, result.Level);
        Assert.Contains(result.Notes, note => note.ProviderId == "b" && note.Reason.Contains("rejected"));
    }

    private sealed class FakeProvider : ILyricsProvider
    {
        private readonly Func<NowPlayingSong, CancellationToken, Task<IReadOnlyList<LyricsTrackCandidate>>> _search;
        private readonly Func<LyricsTrackCandidate, CancellationToken, Task<LyricPayload?>> _fetch;

        public FakeProvider(
            string id,
            Func<NowPlayingSong, CancellationToken, Task<IReadOnlyList<LyricsTrackCandidate>>> search,
            Func<LyricsTrackCandidate, CancellationToken, Task<LyricPayload?>> fetch,
            LyricsCapabilities capabilities = LyricsCapabilities.LineTimed | LyricsCapabilities.WordTimed)
        {
            Id = id;
            _search = search;
            _fetch = fetch;
            Capabilities = capabilities;
        }

        public string Id { get; }

        public string DisplayName => Id;

        public LyricsCapabilities Capabilities { get; }

        public int InvalidateCalls { get; private set; }

        public static FakeProvider LineOnly(string id, LyricPayload payload) =>
            new(id,
                (_, _) => Task.FromResult<IReadOnlyList<LyricsTrackCandidate>>([Candidate(id)]),
                (_, _) => Task.FromResult<LyricPayload?>(payload),
                LyricsCapabilities.LineTimed);

        public static FakeProvider WordOnly(string id, LyricPayload payload) =>
            new(id,
                (_, _) => Task.FromResult<IReadOnlyList<LyricsTrackCandidate>>([Candidate(id)]),
                (_, _) => Task.FromResult<LyricPayload?>(payload),
                LyricsCapabilities.WordTimed);

        public static FakeProvider WithPayload(string id, LyricPayload payload) =>
            new(id,
                (_, _) => Task.FromResult<IReadOnlyList<LyricsTrackCandidate>>([Candidate(id)]),
                (_, _) => Task.FromResult<LyricPayload?>(payload));

        public static FakeProvider Empty(string id) =>
            new(id, EmptySearch, (_, _) => Task.FromResult<LyricPayload?>(null));

        public static FakeProvider Throwing(string id) =>
            new(id,
                (_, _) => throw new InvalidOperationException("simulated provider failure"),
                (_, _) => Task.FromResult<LyricPayload?>(null));

        public static FakeProvider Delayed(string id, TimeSpan delay, bool local = false) =>
            new(id,
                async (_, ct) =>
                {
                    await Task.Delay(delay, ct).ConfigureAwait(false);
                    return new[] { Candidate(id) };
                },
                (_, _) => Task.FromResult<LyricPayload?>(LrcPayload("推迟的歌词")),
                local
                    ? LyricsCapabilities.Local
                    : LyricsCapabilities.LineTimed);

        public Task<IReadOnlyList<LyricsTrackCandidate>> SearchAsync(NowPlayingSong song, CancellationToken cancellationToken) =>
            _search(song, cancellationToken);

        public Task<LyricPayload?> FetchAsync(LyricsTrackCandidate track, CancellationToken cancellationToken) =>
            _fetch(track, cancellationToken);

        public void InvalidateCachedMatch(NowPlayingSong song) => InvalidateCalls++;
    }
}
