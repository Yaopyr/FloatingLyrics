using System.Globalization;
using System.Text.Json;

namespace FloatingLyrics.Core.Netease;

public sealed class LyricCacheStore
{
    private static readonly TimeSpan Ttl = TimeSpan.FromDays(30);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly string _directory;
    private readonly Func<DateTimeOffset> _now;

    public LyricCacheStore(string directory, Func<DateTimeOffset>? now = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = directory;
        _now = now ?? (() => DateTimeOffset.UtcNow);
    }

    public LyricPayload? TryGet(long songId)
    {
        var path = GetPath(songId);
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var entry = JsonSerializer.Deserialize<CacheEntry>(File.ReadAllText(path), JsonOptions);
            if (entry is null)
            {
                return null;
            }

            if (_now() - entry.FetchedAt > Ttl)
            {
                TryDelete(path);
                return null;
            }

            return new LyricPayload(entry.Lrc, entry.TranslationLrc, entry.Yrc);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return null;
        }
    }

    public void Put(long songId, LyricPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);

        try
        {
            Directory.CreateDirectory(_directory);
            var path = GetPath(songId);
            var tempPath = path + ".tmp";
            var entry = new CacheEntry(_now(), payload.Lrc, payload.TranslationLrc, payload.Yrc);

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

    private string GetPath(long songId) =>
        Path.Combine(_directory, songId.ToString(CultureInfo.InvariantCulture) + ".json");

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
        DateTimeOffset FetchedAt,
        string? Lrc,
        string? TranslationLrc,
        string? Yrc);
}
