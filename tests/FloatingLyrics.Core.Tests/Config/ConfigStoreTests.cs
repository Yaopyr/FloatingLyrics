namespace FloatingLyrics.Core.Config;

public class ConfigStoreTests
{
    [Fact]
    public void Store_MissingFile_ReturnsDefaults()
    {
        var dir = Directory.CreateTempSubdirectory("fl-config-");
        var store = new ConfigStore(Path.Combine(dir.FullName, "config.json"));

        var loaded = store.Load();

        Assert.Equal(28, loaded.Appearance.FontSize);
        Assert.Equal(2, loaded.Layout.MaxVisibleLines);
        Assert.False(File.Exists(store.Path));
    }

    [Fact]
    public void Store_RoundTrips_AndBacksUpCorruptFile()
    {
        var dir = Directory.CreateTempSubdirectory("fl-config-");
        var path = Path.Combine(dir.FullName, "config.json");
        var store = new ConfigStore(path);
        var c = AppConfig.CreateDefault();
        c.Appearance.FontSize = 72;
        store.Save(c);
        Assert.Equal(72, store.Load().Appearance.FontSize);

        File.WriteAllText(path, "{ broken");
        var loaded = store.Load();
        Assert.Equal(28, loaded.Appearance.FontSize);
        Assert.Single(Directory.GetFiles(dir.FullName, "config.bad-*.json"));
    }

    [Fact]
    public void Store_AtomicSave_DoesNotLeaveTempFile()
    {
        var dir = Directory.CreateTempSubdirectory("fl-config-");
        var path = Path.Combine(dir.FullName, "config.json");
        var store = new ConfigStore(path);

        store.Save(AppConfig.CreateDefault());
        store.Save(AppConfig.CreateDefault());

        Assert.True(File.Exists(path));
        Assert.Empty(Directory.GetFiles(dir.FullName, "*.tmp"));
    }

    [Fact]
    public void Store_WritesCamelCaseIndentedJsonWithStringEnums()
    {
        var dir = Directory.CreateTempSubdirectory("fl-config-");
        var path = Path.Combine(dir.FullName, "config.json");
        var store = new ConfigStore(path);

        store.Save(AppConfig.CreateDefault());
        var json = File.ReadAllText(path);

        Assert.Contains("\"fontSize\": 28", json);
        Assert.Contains("\"colorMode\": \"singleColor\"", json);
        Assert.Contains("\"palette\": \"neon\"", json);
        Assert.Contains("\"motionMode\": \"perCharacter\"", json);
        Assert.Contains(Environment.NewLine + "  \"appearance\"", json);
    }

    [Fact]
    public void Store_SerializeIsDeterministicAndReflectsChanges()
    {
        var first = AppConfig.CreateDefault();
        var second = AppConfig.CreateDefault();

        Assert.Equal(ConfigStore.Serialize(first), ConfigStore.Serialize(second));

        second.Appearance.FontSize = 30;
        Assert.NotEqual(ConfigStore.Serialize(first), ConfigStore.Serialize(second));
    }

    [Fact]
    public void Store_LoadNormalizesOutOfRangeValues()
    {
        var dir = Directory.CreateTempSubdirectory("fl-config-");
        var path = Path.Combine(dir.FullName, "config.json");
        var store = new ConfigStore(path);
        File.WriteAllText(path, """
            {
              "appearance": { "fontSize": 999, "opacity": 0, "fontFamily": "" },
              "animation": { "speedMultiplier": 99 },
              "layout": { "maxVisibleLines": 99 },
              "lyrics": { "syncOffsetSeconds": -99 }
            }
            """);

        var loaded = store.Load();

        Assert.Equal(160, loaded.Appearance.FontSize);
        Assert.Equal(0.2, loaded.Appearance.Opacity);
        Assert.Equal("Yu Gothic", loaded.Appearance.FontFamily);
        Assert.Equal(2.0, loaded.Animation.SpeedMultiplier);
        Assert.Equal(5, loaded.Layout.MaxVisibleLines);
        Assert.Equal(-5, loaded.Lyrics.SyncOffsetSeconds);
    }

    [Fact]
    public void Store_LoadPartialJson_FillsDefaults()
    {
        var dir = Directory.CreateTempSubdirectory("fl-config-");
        var path = Path.Combine(dir.FullName, "config.json");
        var store = new ConfigStore(path);
        File.WriteAllText(path, """{ "appearance": { "fontSize": 60 } }""");

        var loaded = store.Load();

        Assert.Equal(60, loaded.Appearance.FontSize);
        Assert.Equal("Yu Gothic", loaded.Appearance.FontFamily);
        Assert.Equal(2, loaded.Layout.MaxVisibleLines);
        Assert.Equal(string.Empty, loaded.System.ToggleHotkey);
    }

    [Fact]
    public void Store_LegacyJsonMissingFontSizeVariationMode_DefaultsToWholeLine()
    {
        var dir = Directory.CreateTempSubdirectory("fl-config-");
        var path = Path.Combine(dir.FullName, "config.json");
        var store = new ConfigStore(path);
        File.WriteAllText(path, """
            {
              "appearance": { "fontSize": 28, "fontSizeVariation": 0.2 }
            }
            """);

        var loaded = store.Load();

        Assert.Equal(FontSizeVariationMode.WholeLine, loaded.Appearance.FontSizeVariationMode);
    }

    [Fact]
    public void Store_BackupNameUsesTimestampFormat()
    {
        var dir = Directory.CreateTempSubdirectory("fl-config-");
        var path = Path.Combine(dir.FullName, "config.json");
        var store = new ConfigStore(path);
        File.WriteAllText(path, "not json at all");

        store.Load();

        var backup = Assert.Single(Directory.GetFiles(dir.FullName, "config.bad-*.json"));
        Assert.Matches(@"^config\.bad-\d{14}\.json$", Path.GetFileName(backup));
    }

    [Fact]
    public void Store_LegacyJsonMissingNeteaseMemoryClock_DefaultsToEnabled()
    {
        var dir = Directory.CreateTempSubdirectory("fl-config-");
        var path = Path.Combine(dir.FullName, "config.json");
        var store = new ConfigStore(path);
        File.WriteAllText(path, """{ "system": { "followAnyPlayer": true } }""");

        var loaded = store.Load();

        Assert.True(loaded.System.NeteaseMemoryClock);
    }

    [Fact]
    public void Store_LegacyJsonMissingMusicReactive_DefaultsToOff()
    {
        var dir = Directory.CreateTempSubdirectory("fl-config-");
        var path = Path.Combine(dir.FullName, "config.json");
        var store = new ConfigStore(path);
        File.WriteAllText(path, """{ "animation": { "elastic": false } }""");

        var loaded = store.Load();

        Assert.False(loaded.Animation.MusicReactiveEnabled);
        Assert.Equal(0.1, loaded.Animation.MusicReactiveIntensity);
    }
}
