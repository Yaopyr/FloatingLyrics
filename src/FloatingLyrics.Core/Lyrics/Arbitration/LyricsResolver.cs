using System.Collections.Concurrent;
using FloatingLyrics.Core.Matching;

namespace FloatingLyrics.Core.Lyrics.Arbitration;

/// <summary>
/// Concurrent multi-source lyrics resolver and arbiter (ADR-0007). Every enabled
/// source is queried concurrently with a per-source timeout; the whole lookup
/// runs under a total budget. Source failures, timeouts and empty results are
/// isolated and recorded as notes without disabling the other sources.
/// Arbitration follows configured source order: the first qualified line-level
/// source is the baseline; its own word lyrics are adopted directly, otherwise
/// later word-timed candidates are upgraded only after passing the consistency
/// check. With no line-level baseline anywhere, the first qualified word-only
/// candidate is adopted.
/// </summary>
public sealed class LyricsResolver
{
    public static readonly TimeSpan DefaultPerSourceTimeout = TimeSpan.FromSeconds(3.5);
    public static readonly TimeSpan DefaultTotalBudget = TimeSpan.FromSeconds(12);

    private readonly IReadOnlyList<ILyricsProvider> _providers;
    private readonly TimeSpan _perSourceTimeout;
    private readonly TimeSpan _totalBudget;
    private readonly LyricDocumentBuilder _builder;

    public LyricsResolver(
        IEnumerable<ILyricsProvider> providers,
        TimeSpan? perSourceTimeout = null,
        TimeSpan? totalBudget = null,
        LyricDocumentBuilder? builder = null)
    {
        ArgumentNullException.ThrowIfNull(providers);
        _providers = providers.ToList();
        _perSourceTimeout = perSourceTimeout ?? DefaultPerSourceTimeout;
        _totalBudget = totalBudget ?? DefaultTotalBudget;
        _builder = builder ?? new LyricDocumentBuilder();
    }

    /// <summary>Enabled providers in configured priority order.</summary>
    public IReadOnlyList<ILyricsProvider> Providers => _providers;

    /// <summary>Forwards a match-cache invalidation to every enabled source.</summary>
    public void InvalidateCachedMatch(NowPlayingSong song)
    {
        foreach (var provider in _providers)
        {
            provider.InvalidateCachedMatch(song);
        }
    }

    public async Task<LyricsResolution> ResolveAsync(NowPlayingSong song, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(song);
        cancellationToken.ThrowIfCancellationRequested();

        var notes = new ConcurrentQueue<LyricResolutionNote>();
        using var budgetCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budgetCts.CancelAfter(_totalBudget);

        var tasks = _providers
            .Select(provider => ResolveSourceAsync(provider, song, budgetCts.Token, cancellationToken, notes))
            .ToList();
        var results = await Task.WhenAll(tasks).ConfigureAwait(false);

        var qualified = results.Where(result => result is not null).Cast<SourceResult>().ToList();
        return Arbitrate(qualified, notes);
    }

    private async Task<SourceResult?> ResolveSourceAsync(
        ILyricsProvider provider,
        NowPlayingSong song,
        CancellationToken budgetToken,
        CancellationToken externalToken,
        ConcurrentQueue<LyricResolutionNote> notes)
    {
        // Local sources (files on disk, etc.) are exempt from the per-source
        // timeout and the overall budget: they are waited on instead of being
        // cancelled. Network sources keep the budget-linked timeout wrapper.
        var isLocal = provider.Capabilities.HasFlag(LyricsCapabilities.Local);
        using var sourceCts = CancellationTokenSource.CreateLinkedTokenSource(
            isLocal ? externalToken : budgetToken);
        if (!isLocal)
        {
            sourceCts.CancelAfter(_perSourceTimeout);
        }

        try
        {
            var candidates = await provider.SearchAsync(song, sourceCts.Token).ConfigureAwait(false);
            if (candidates is null || candidates.Count == 0)
            {
                notes.Enqueue(new LyricResolutionNote(provider.Id, "no qualified candidate."));
                return null;
            }

            var payload = await provider.FetchAsync(candidates[0], sourceCts.Token).ConfigureAwait(false);
            if (payload is null)
            {
                notes.Enqueue(new LyricResolutionNote(provider.Id, "no lyric payload."));
                return null;
            }

            var lineDocument = _builder.Build(payload.Lrc, payload.TranslationLrc, null, WordFormat.Yrc);
            var wordDocument = _builder.Build(null, null, payload.WordLyrics, payload.WordFormat);
            var hasLine = lineDocument.Lines.Count > 0;
            var hasWord = wordDocument.Lines.Count > 0;
            if (!hasLine && !hasWord)
            {
                notes.Enqueue(new LyricResolutionNote(provider.Id, "payload has no parseable lines."));
                return null;
            }

            return new SourceResult(
                provider,
                payload,
                hasLine ? lineDocument : null,
                hasWord ? wordDocument : null,
                hasLine,
                hasWord);
        }
        catch (OperationCanceledException) when (!externalToken.IsCancellationRequested)
        {
            notes.Enqueue(new LyricResolutionNote(provider.Id, "timed out or cancelled."));
            return null;
        }
        catch (Exception ex)
        {
            notes.Enqueue(new LyricResolutionNote(provider.Id, $"{ex.GetType().Name}: {ex.Message}"));
            return null;
        }
    }

    private LyricsResolution Arbitrate(List<SourceResult> qualified, ConcurrentQueue<LyricResolutionNote> notes)
    {
        var baseline = qualified.FirstOrDefault(result => result.HasLine);
        if (baseline is not null)
        {
            if (baseline.HasWord)
            {
                return Adopt(baseline, LyricGranularity.WordTimed, notes);
            }

            foreach (var candidate in qualified.Where(result => result.HasWord && !ReferenceEquals(result, baseline)))
            {
                var check = LyricConsistencyChecker.Check(baseline.LineDocument!, candidate.WordDocument!);
                if (check.Passed)
                {
                    return Adopt(candidate, LyricGranularity.WordTimed, notes);
                }

                notes.Enqueue(new LyricResolutionNote(
                    candidate.Provider.Id,
                    $"word candidate rejected: {check.Reason}"));
            }

            return Adopt(baseline, LyricGranularity.LineTimed, notes);
        }

        var wordOnly = qualified.FirstOrDefault(result => result.HasWord);
        return wordOnly is not null
            ? Adopt(wordOnly, LyricGranularity.WordTimed, notes)
            : LyricsResolution.NotFound(notes.ToList());
    }

    private static LyricsResolution Adopt(
        SourceResult result,
        LyricGranularity level,
        ConcurrentQueue<LyricResolutionNote> notes) =>
        new(
            true,
            result.Provider.Id,
            result.Provider.DisplayName,
            level,
            result.Payload,
            notes.ToList());

    private sealed record SourceResult(
        ILyricsProvider Provider,
        LyricPayload Payload,
        LyricDocument? LineDocument,
        LyricDocument? WordDocument,
        bool HasLine,
        bool HasWord);
}
