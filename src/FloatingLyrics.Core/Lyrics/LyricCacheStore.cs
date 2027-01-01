using System.Globalization;
using System.Text.Json;

namespace FloatingLyrics.Core.Lyrics;

/// <summary>
/// Versioned, tiered-TTL lyric payload cache. Entries are keyed by
/// "provider id + that provider's track key + schema version"
/// (<see cref="SchemaVersion"/>); entries missing or carrying a different
/// schema version are treated as misses and lazily removed. Word-timed
/// lyrics live 30 days, line-only lyrics 24 hours, and empty results are
/// never written. Local-file lyrics are read directly by their source and
/// are never routed through this cache.
/// </summary>
public sealed class LyricCacheStore
{
    public const int SchemaVersion = 2;

    private static readonly TimeSpan WordLyricTtl = TimeSpan.FromDays(30);
    private static readonly TimeSpan LineLyricTtl = TimeSpan.FromHours(24);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly string _directory;
    private readonly Func<DateTimeOffset> _now;

    public LyricCacheStore(string directory, Func<DateTimeOffset>? now = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = directory;
        _now = now ?? (() => DateTimeOffset.UtcNow);
    }

    public LyricPayload? TryGet(string providerId, string trackKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(trackKey);

        try
        {
            var path = GetPath(providerId, trackKey);
            if (File.Exists(path))
            {
                var entry = JsonSerializer.Deserialize<CacheEntry>(File.ReadAllText(path), JsonOptions);
                if (entry is null)
                {
                    return null;
                }

                // Schema mismatch (including pre-versioning shapes) is a miss;
                // the stale file is removed lazily on this read.
                if (entry.SchemaVersion != SchemaVersion)
                {
                    TryDelete(path);
                    return null;
                }

                var ttl = entry.HasWordLyrics ? WordLyricTtl : LineLyricTtl;
                if (_now() - entry.FetchedAt > ttl)
                {
                    TryDelete(path);
                    return null;
                }

                return new LyricPayload(
                    entry.Lrc,
                    entry.TranslationLrc,
                    entry.WordLyrics,
                    entry.WordFormat,
                    entry.Romalrc);
            }

            // Legacy pre-versioning files were named {trackKey}.json (old
            // songId cache). They cannot match any current key; remove them
            // lazily on the first miss that touches this track.
            var legacyPath = Path.Combine(_directory, SafeFileName(trackKey) + ".json");
            if (File.Exists(legacyPath))
            {
                TryDelete(legacyPath);
            }

            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return null;
        }
    }

    public void Put(string providerId, string trackKey, LyricPayload payload)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(trackKey);
        ArgumentNullException.ThrowIfNull(payload);

        // Empty results: no line-level and no word lyrics are not cached.
        if (string.IsNullOrWhiteSpace(payload.Lrc) && string.IsNullOrWhiteSpace(payload.WordLyrics))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(_directory);
            var path = GetPath(providerId, trackKey);
            var tempPath = path + ".tmp";
            var entry = new CacheEntry(
                SchemaVersion,
                _now(),
                HasWordLyrics(payload),
                payload.Lrc,
                payload.TranslationLrc,
                payload.WordLyrics,
                payload.WordFormat,
                payload.Romalrc);

            File.WriteAllText(tempPath, JsonSerializer.Serialize(entry, JsonOptions));
            File.Move(tempPath, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // The lyric cache is best effort; a failed write only costs a refetch.
        }
    }

    public void Clear()
    {
        try
        {
            if (!Directory.Exists(_directory))
            {
                return;
            }

            foreach (var file in Directory.EnumerateFiles(_directory, "*.json"))
            {
                TryDelete(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort cleanup.
        }
    }

    private string GetPath(string providerId, string trackKey) =>
        Path.Combine(
            _directory,
            $"{SafeFileName(providerId)}--{SafeFileName(trackKey)}--v{SchemaVersion.ToString(CultureInfo.InvariantCulture)}.json");

    private static bool HasWordLyrics(LyricPayload payload) =>
        !string.IsNullOrWhiteSpace(payload.WordLyrics);

    private static string SafeFileName(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = value.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (Array.IndexOf(invalid, chars[i]) >= 0)
            {
                chars[i] = '_';
            }
        }

        return new string(chars);
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // An entry that cannot be deleted simply expires on the next read.
        }
    }

    private sealed record CacheEntry(
        int SchemaVersion,
        DateTimeOffset FetchedAt,
        bool HasWordLyrics,
        string? Lrc,
        string? TranslationLrc,
        string? WordLyrics,
        WordFormat WordFormat,
        string? Romalrc);
}
