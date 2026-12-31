using System.Globalization;
using System.Text.Json;

namespace FloatingLyrics.Core.Lyrics.Providers.Netease;

public sealed class SongMatchCacheStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly string _path;
    private readonly Dictionary<string, long> _entries;

    public SongMatchCacheStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = path;
        _entries = Load(path);
    }

    public long? TryGet(string title, string artist, TimeSpan duration) =>
        _entries.TryGetValue(BuildKey(title, artist, duration), out var songId) ? songId : null;

    public void Put(string title, string artist, TimeSpan duration, long songId)
    {
        _entries[BuildKey(title, artist, duration)] = songId;
        Save();
    }

    public void Remove(string title, string artist, TimeSpan duration)
    {
        if (_entries.Remove(BuildKey(title, artist, duration)))
        {
            Save();
        }
    }

    private static string BuildKey(string title, string artist, TimeSpan duration)
    {
        var seconds = (long)Math.Round(duration.TotalSeconds, MidpointRounding.AwayFromZero);
        return $"{title}|{artist}|{seconds.ToString(CultureInfo.InvariantCulture)}";
    }

    private static Dictionary<string, long> Load(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return new Dictionary<string, long>(StringComparer.Ordinal);
            }

            return JsonSerializer.Deserialize<Dictionary<string, long>>(File.ReadAllText(path), JsonOptions)
                ?? new Dictionary<string, long>(StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return new Dictionary<string, long>(StringComparer.Ordinal);
        }
    }

    private void Save()
    {
        try
        {
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var tempPath = _path + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(_entries, JsonOptions));
            File.Move(tempPath, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // The match cache is best effort; a failed write only costs a re-search.
        }
    }
}
