using FloatingLyrics.Core.Lyrics.Providers.Netease;

namespace FloatingLyrics.Core.Lyrics;

public class CacheStoreTests
{
    [Fact]
    public void LyricCache_RoundTripsNewVersionedKey()
    {
        var directory = CreateTempDirectory();
        try
        {
            var store = new LyricCacheStore(directory);
            var payload = new LyricPayload("[00:01.00]你好", "[00:01.00]Hello", "[1000,1000](1000,200,0)你");

            store.Put("netease", "1", payload);

            Assert.Equal(payload, store.TryGet("netease", "1"));
            Assert.True(File.Exists(Path.Combine(directory, "netease--1--v2.json")));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void LyricCache_MissesLegacySongIdFileAndCleansItUp()
    {
        var directory = CreateTempDirectory();
        try
        {
            // Pre-versioning files were named {songId}.json with no schema field.
            var legacyFile = Path.Combine(directory, "1.json");
            File.WriteAllText(
                legacyFile,
                "{\"fetchedAt\":\"2026-01-01T00:00:00+00:00\",\"lrc\":\"[00:01.00]你好\",\"translationLrc\":null,\"yrc\":null}");
            var store = new LyricCacheStore(directory);

            Assert.Null(store.TryGet("netease", "1"));
            Assert.False(File.Exists(legacyFile));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void LyricCache_MissesSchemaVersionMismatchAndCleansItUp()
    {
        var directory = CreateTempDirectory();
        try
        {
            var staleFile = Path.Combine(directory, "netease--1--v2.json");
            File.WriteAllText(
                staleFile,
                "{\"schemaVersion\":1,\"fetchedAt\":\"2026-01-01T00:00:00+00:00\",\"hasWordLyrics\":true,\"lrc\":\"[00:01.00]你好\"}");
            var store = new LyricCacheStore(directory);

            Assert.Null(store.TryGet("netease", "1"));
            Assert.False(File.Exists(staleFile));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void LyricCache_WordLyricTtlIsThirtyDays()
    {
        var directory = CreateTempDirectory();
        try
        {
            var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            var store = new LyricCacheStore(directory, () => now);
            var payload = new LyricPayload("[00:01.00]你好", null, "[1000,1000](1000,200,0)你");

            store.Put("netease", "1", payload);

            now = now.AddDays(29);
            Assert.Equal(payload, store.TryGet("netease", "1"));

            now = now.AddDays(1);
            Assert.Equal(payload, store.TryGet("netease", "1"));

            now = now.AddDays(1);
            Assert.Null(store.TryGet("netease", "1"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void LyricCache_LineOnlyTtlIsTwentyFourHours()
    {
        var directory = CreateTempDirectory();
        try
        {
            var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            var store = new LyricCacheStore(directory, () => now);
            var payload = new LyricPayload("[00:01.00]你好", null, null);

            store.Put("netease", "1", payload);

            now = now.AddHours(23);
            Assert.Equal(payload, store.TryGet("netease", "1"));

            now = now.AddHours(1);
            Assert.Equal(payload, store.TryGet("netease", "1"));

            now = now.AddHours(1);
            Assert.Null(store.TryGet("netease", "1"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void LyricCache_DoesNotWriteEmptyResult()
    {
        var directory = CreateTempDirectory();
        try
        {
            var store = new LyricCacheStore(directory);

            store.Put("netease", "1", new LyricPayload(null, null, null));
            store.Put("netease", "2", new LyricPayload(null, "[00:01.00]翻译", null));

            Assert.Empty(Directory.EnumerateFiles(directory, "*.json"));
            Assert.Null(store.TryGet("netease", "1"));
            Assert.Null(store.TryGet("netease", "2"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void LyricCache_IsolatesProvidersAndKeys()
    {
        var directory = CreateTempDirectory();
        try
        {
            var store = new LyricCacheStore(directory);
            store.Put("netease", "1", new LyricPayload("[00:01.00]你好", null, null));
            store.Put("kugou", "1", new LyricPayload("[00:02.00]再见", null, null));
            store.Put("netease", "2", new LyricPayload("[00:03.00]晚安", null, null));

            Assert.Null(store.TryGet("netease", "3"));
            Assert.Equal("[00:01.00]你好", store.TryGet("netease", "1")!.Lrc);
            Assert.Equal("[00:02.00]再见", store.TryGet("kugou", "1")!.Lrc);
            Assert.Equal("[00:03.00]晚安", store.TryGet("netease", "2")!.Lrc);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void LyricCache_IgnoresCorruptEntry()
    {
        var directory = CreateTempDirectory();
        try
        {
            File.WriteAllText(Path.Combine(directory, "netease--1--v2.json"), "{not json");
            var store = new LyricCacheStore(directory);

            Assert.Null(store.TryGet("netease", "1"));

            store.Put("netease", "1", new LyricPayload("[00:01.00]你好", null, null));
            Assert.Equal("[00:01.00]你好", store.TryGet("netease", "1")!.Lrc);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void LyricCache_ClearsAllEntries()
    {
        var directory = CreateTempDirectory();
        try
        {
            var store = new LyricCacheStore(directory);
            store.Put("netease", "1", new LyricPayload("[00:01.00]你好", null, null));
            store.Put("netease", "2", new LyricPayload("[00:02.00]再见", null, null));

            store.Clear();

            Assert.Null(store.TryGet("netease", "1"));
            Assert.Null(store.TryGet("netease", "2"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void SongMatchCache_RoundTripsAndRemoves()
    {
        var directory = CreateTempDirectory();
        try
        {
            var path = Path.Combine(directory, "matches.json");
            var store = new SongMatchCacheStore(path);
            var duration = TimeSpan.FromSeconds(325);

            Assert.Null(store.TryGet("起风了", "买辣椒也用券", duration));

            store.Put("起风了", "买辣椒也用券", duration, 42);
            Assert.Equal(42, store.TryGet("起风了", "买辣椒也用券", duration));

            var reloaded = new SongMatchCacheStore(path);
            Assert.Equal(42, reloaded.TryGet("起风了", "买辣椒也用券", duration));

            store.Remove("起风了", "买辣椒也用券", duration);
            Assert.Null(store.TryGet("起风了", "买辣椒也用券", duration));
            Assert.Null(new SongMatchCacheStore(path).TryGet("起风了", "买辣椒也用券", duration));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void SongMatchCache_RoundsDurationToNearestSecond()
    {
        var directory = CreateTempDirectory();
        try
        {
            var store = new SongMatchCacheStore(Path.Combine(directory, "matches.json"));

            store.Put("起风了", "买辣椒也用券", TimeSpan.FromSeconds(325.4), 42);

            Assert.Equal(42, store.TryGet("起风了", "买辣椒也用券", TimeSpan.FromSeconds(325)));
            Assert.Null(store.TryGet("起风了", "买辣椒也用券", TimeSpan.FromSeconds(326)));
            Assert.Null(store.TryGet("晴天", "买辣椒也用券", TimeSpan.FromSeconds(325)));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void SongMatchCache_ToleratesCorruptFile()
    {
        var directory = CreateTempDirectory();
        try
        {
            var path = Path.Combine(directory, "matches.json");
            File.WriteAllText(path, "{not json");

            var store = new SongMatchCacheStore(path);

            Assert.Null(store.TryGet("起风了", "买辣椒也用券", TimeSpan.FromSeconds(325)));
            store.Put("起风了", "买辣椒也用券", TimeSpan.FromSeconds(325), 42);
            Assert.Equal(42, store.TryGet("起风了", "买辣椒也用券", TimeSpan.FromSeconds(325)));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string CreateTempDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "fl-ticket12-cache-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }
}
