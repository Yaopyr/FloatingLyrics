using System.Diagnostics;
using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Matching;

namespace FloatingLyrics.Core.Lyrics.Providers.Qq;

/// <summary>
/// Placeholder QQ Music provider. It declares word-timed capability so a future
/// QRC integration only fills in the fetch implementation; for now every call
/// reports unavailable without throwing. No <c>.qrc</c> parsing is attempted.
/// </summary>
public sealed class QqLyricsProvider : ILyricsProvider
{
    public string Id => LyricsProviderIds.Qq;

    public string DisplayName => "QQ音乐";

    public LyricsCapabilities Capabilities => LyricsCapabilities.WordTimed;

    public Task<IReadOnlyList<LyricsTrackCandidate>> SearchAsync(
        NowPlayingSong song,
        CancellationToken cancellationToken)
    {
        Trace.TraceWarning("QQ lyrics provider is a stub; returning no candidates.");
        return Task.FromResult<IReadOnlyList<LyricsTrackCandidate>>([]);
    }

    public Task<LyricPayload?> FetchAsync(
        LyricsTrackCandidate track,
        CancellationToken cancellationToken)
    {
        Trace.TraceWarning("QQ lyrics provider is a stub; returning no payload.");
        return Task.FromResult<LyricPayload?>(null);
    }
}
