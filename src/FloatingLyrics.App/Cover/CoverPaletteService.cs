using FloatingLyrics.Core.Cover;

namespace FloatingLyrics.App.Cover;

/// <summary>
/// 封面调色板 pipeline for the app: decodes cover bytes with the shared 96 px
/// short-side policy (<see cref="CoverPixelDecoder.DecodePixels"/>), runs the
/// Core extractor over the pixels and caches the result per 曲目指纹 so
/// repeated playback samples of the same track neither re-decode nor
/// re-extract.
/// <para>
/// The cache is bounded (least-recently-used eviction). A missing thumbnail
/// (<c>null</c> or empty bytes) yields <c>null</c> without touching the cache;
/// undecodable bytes or an extraction that yields no readable colour are
/// cached as <c>null</c> for that track so the failure is not recomputed on
/// every sample. Instances are safe to call from a background thread.
/// </para>
/// </summary>
internal sealed class CoverPaletteService
{
    /// <summary>
    /// Maximum number of track fingerprints whose palette is cached: the
    /// current track plus the handful of recent ones a listener skips back and
    /// forth between. Each entry is only a track key and five colours, so the
    /// working set is tiny, and bounding it keeps a long session from growing
    /// the dictionary forever.
    /// </summary>
    internal const int CacheCapacity = 8;

    private readonly Func<byte[], CoverPalette?> _extract;
    private readonly object _gate = new();
    private readonly Dictionary<string, LinkedListNode<CacheEntry>> _entries = new(StringComparer.Ordinal);
    private readonly LinkedList<CacheEntry> _recency = new();

    public CoverPaletteService(Func<byte[], CoverPalette?>? extract = null)
    {
        _extract = extract ?? ExtractPalette;
    }

    /// <summary>
    /// Default producer: decode the cover at the shared cap and extract the
    /// palette from the pixels. Any decode or extraction failure yields null.
    /// </summary>
    public static CoverPalette? ExtractPalette(byte[] coverBytes)
    {
        if (coverBytes is null || coverBytes.Length == 0)
        {
            return null;
        }

        var pixels = CoverPixelDecoder.DecodePixels(coverBytes);
        if (pixels is null)
        {
            return null;
        }

        return CoverPaletteExtractor.Extract(pixels.Value.Bgra, pixels.Value.Width, pixels.Value.Height);
    }

    /// <summary>
    /// Returns the 封面调色板 for <paramref name="trackKey"/>, extracting it
    /// on first use. Returns <c>null</c> when the track has no cover bytes or
    /// the cover cannot produce a palette.
    /// </summary>
    public CoverPalette? Get(string trackKey, byte[]? coverBytes)
    {
        if (string.IsNullOrEmpty(trackKey) || coverBytes is null || coverBytes.Length == 0)
        {
            return null;
        }

        lock (_gate)
        {
            if (_entries.TryGetValue(trackKey, out var node))
            {
                _recency.Remove(node);
                _recency.AddLast(node);
                return node.Value.Palette;
            }
        }

        // Decode and extract outside the lock: a slow decode for one track must
        // not block cache reads for another.
        var palette = _extract(coverBytes);

        lock (_gate)
        {
            if (_entries.TryGetValue(trackKey, out var existing))
            {
                // Another caller computed the same track while this one ran.
                _recency.Remove(existing);
                _recency.AddLast(existing);
                return existing.Value.Palette;
            }

            var node = _recency.AddLast(new CacheEntry(trackKey, palette));
            _entries[trackKey] = node;
            while (_recency.Count > CacheCapacity)
            {
                var oldest = _recency.First!;
                _recency.RemoveFirst();
                _entries.Remove(oldest.Value.TrackKey);
            }

            return palette;
        }
    }

    private readonly record struct CacheEntry(string TrackKey, CoverPalette? Palette);
}
