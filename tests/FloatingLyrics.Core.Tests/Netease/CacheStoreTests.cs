namespace FloatingLyrics.Core.Netease;

public class CacheStoreTests
{
    [Fact]
    public void LyricCache_ExpiresAfter30Days()
    {
        var directory = CreateTempDirectory();
        try
        {
            var now = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            var store = new LyricCacheStore(directory, () => now);
            var payload = new LyricPayload("[00:01.00]你好", "[00:01.00]Hello", null);

            store.Put(1, payload);
            Assert.Equal(payload, store.TryGet(1));

            now = now.AddDays(29);
            Assert.Equal(payload, store.TryGet(1));

            now = now.AddDays(2);
            Assert.Null(store.TryGet(1));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void LyricCache_IsolatesSongsAndClears()
    {
        var directory = CreateTempDirectory();
        try
        {
            var store = new LyricCacheStore(directory);
            store.Put(1, new LyricPayload("[00:01.00]你好", null, null));
            store.Put(2, new LyricPayload("[00:02.00]再见", null, null));

            Assert.Null(store.TryGet(3));

            store.Clear();

            Assert.Null(store.TryGet(1));
            Assert.Null(store.TryGet(2));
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
            File.WriteAllText(Path.Combine(directory, "1.json"), "{not json");
            var store = new LyricCacheStore(directory);

            Assert.Null(store.TryGet(1));

            store.Put(1, new LyricPayload("[00:01.00]你好", null, null));
            Assert.Equal("[00:01.00]你好", store.TryGet(1)!.Lrc);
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
        var directory = Path.Combine(Path.GetTempPath(), "fl-task9-cache-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }
}
