using System.Text.Json;
using System.Text.Json.Serialization;
using FloatingLyrics.Core.Lyrics;

namespace FloatingLyrics.Core.Config;

public class AppConfigTests
{
    [Fact]
    public void Defaults_MatchSpec()
    {
        var c = AppConfig.CreateDefault();
        Assert.Equal(28, c.Appearance.FontSize);
        Assert.Equal(2, c.Layout.MaxVisibleLines);
        Assert.Equal(0, c.Layout.Margin);
        Assert.Equal(0, c.Layout.Gap);
        Assert.Equal(0.3, c.Layout.MaxWidthRatio);
        Assert.False(c.Lyrics.ShowTranslation);
        Assert.Equal(string.Empty, c.System.ToggleHotkey);
    }

    [Fact]
    public void Defaults_CoverRemainingSpecRows()
    {
        var c = AppConfig.CreateDefault();

        Assert.Equal("Yu Gothic", c.Appearance.FontFamily);
        Assert.Equal("Medium", c.Appearance.FontWeight);
        Assert.Equal(1, c.Appearance.Opacity);
        Assert.Equal(ColorMode.SingleColor, c.Appearance.ColorMode);
        Assert.Equal(PalettePreset.Neon, c.Appearance.Palette);
        Assert.True(c.Appearance.OutlineEnabled);
        Assert.Equal("#0000FF", c.Appearance.OutlineColor);
        Assert.Equal(0.52, c.Appearance.OutlineThickness);
        Assert.Equal(0.5, c.Appearance.GlowStrength);
        Assert.Equal(0.2, c.Appearance.FontSizeVariation);

        Assert.True(c.Animation.Elastic);
        Assert.True(c.Animation.Rotate);
        Assert.True(c.Animation.FlyIn);
        Assert.Equal(1.2, c.Animation.SpeedMultiplier);
        Assert.Equal(3, c.Animation.JitterPixels);
        Assert.Equal(5, c.Animation.JitterDegrees);
        Assert.Equal(600, c.Animation.FadeOutMs);

        Assert.True(c.Layout.AvoidOverlap);
        Assert.Empty(c.Layout.Monitors);

        Assert.Equal(0, c.Lyrics.SyncOffsetSeconds);

        Assert.False(c.System.FollowAnyPlayer);
        Assert.False(c.System.AutoStart);
        Assert.Equal(string.Empty, c.System.PauseHotkey);
        Assert.Equal(string.Empty, c.System.SettingsHotkey);
    }

    [Fact]
    public void Normalize_ClampsOutOfRangeValues()
    {
        var c = AppConfig.CreateDefault();
        c.Appearance.FontSize = 999;
        c.Appearance.Opacity = 0;
        c.Layout.MaxVisibleLines = 99;
        c.Lyrics.SyncOffsetSeconds = -99;
        c.Animation.SpeedMultiplier = 99;
        c.Normalize();
        Assert.Equal(160, c.Appearance.FontSize);
        Assert.Equal(0.2, c.Appearance.Opacity);
        Assert.Equal(5, c.Layout.MaxVisibleLines);
        Assert.Equal(-5, c.Lyrics.SyncOffsetSeconds);
        Assert.Equal(2.0, c.Animation.SpeedMultiplier);
    }

    [Fact]
    public void Normalize_SeedsExitEffectsFromLegacySingleEffect()
    {
        var c = AppConfig.CreateDefault();
        c.Animation.ExitEffects = [];
        c.Animation.ExitEffect = ExitEffect.Dust;

        c.Normalize();

        Assert.Equal(new[] { ExitEffect.Dust }, c.Animation.ExitEffects);
        Assert.Equal(ExitEffect.Dust, c.Animation.ExitEffect);
    }

    [Fact]
    public void Normalize_DeduplicatesExitEffectsAndKeepsTheFirstAsLegacyValue()
    {
        var c = AppConfig.CreateDefault();
        c.Animation.ExitEffects = [ExitEffect.Fade, ExitEffect.Dust, ExitEffect.Fade];
        c.Animation.ExitEffect = ExitEffect.Scatter;

        c.Normalize();

        Assert.Equal(new[] { ExitEffect.Fade, ExitEffect.Dust }, c.Animation.ExitEffects);
        Assert.Equal(ExitEffect.Fade, c.Animation.ExitEffect);
    }

    [Fact]
    public void Normalize_ClampsLowerBoundsAndUnboundedRanges()
    {
        var c = AppConfig.CreateDefault();
        c.Appearance.FontSize = 1;
        c.Appearance.GlowStrength = 5;
        c.Appearance.FontSizeVariation = -1;
        c.Appearance.OutlineThickness = -2;
        c.Animation.SpeedMultiplier = 0;
        c.Animation.FadeOutMs = -5;
        c.Animation.JitterPixels = -1;
        c.Animation.JitterDegrees = -1;
        c.Layout.MaxVisibleLines = 0;
        c.Layout.Margin = -10;
        c.Layout.Gap = -10;
        c.Layout.MaxWidthRatio = 5;
        c.Lyrics.SyncOffsetSeconds = 99;

        c.Normalize();

        Assert.Equal(20, c.Appearance.FontSize);
        Assert.Equal(1, c.Appearance.GlowStrength);
        Assert.Equal(0, c.Appearance.FontSizeVariation);
        Assert.Equal(0, c.Appearance.OutlineThickness);
        Assert.Equal(0.3, c.Animation.SpeedMultiplier);
        Assert.Equal(0, c.Animation.FadeOutMs);
        Assert.Equal(0, c.Animation.JitterPixels);
        Assert.Equal(0, c.Animation.JitterDegrees);
        Assert.Equal(1, c.Layout.MaxVisibleLines);
        Assert.Equal(0, c.Layout.Margin);
        Assert.Equal(0, c.Layout.Gap);
        Assert.Equal(1, c.Layout.MaxWidthRatio);
        Assert.Equal(5, c.Lyrics.SyncOffsetSeconds);
    }

    [Fact]
    public void Normalize_ClampsJitterToDocumentedUpperBounds()
    {
        var c = AppConfig.CreateDefault();
        c.Animation.JitterPixels = 100;
        c.Animation.JitterDegrees = 90;

        c.Normalize();

        Assert.Equal(8, c.Animation.JitterPixels);
        Assert.Equal(10, c.Animation.JitterDegrees);
    }

    [Fact]
    public void Normalize_FixesEmptyFontFamily()
    {
        var c = AppConfig.CreateDefault();
        c.Appearance.FontFamily = "   ";
        c.Appearance.FontWeight = "";
        c.Appearance.OutlineColor = "";
        c.Appearance.SingleColor = "";
        c.System.ToggleHotkey = "";
        c.System.PauseHotkey = null!;
        c.System.SettingsHotkey = "  ";
        c.Normalize();

        Assert.Equal("Yu Gothic", c.Appearance.FontFamily);
        Assert.Equal("Medium", c.Appearance.FontWeight);
        Assert.Equal("#0000FF", c.Appearance.OutlineColor);
        Assert.Equal("#FFFFFF", c.Appearance.SingleColor);
        Assert.Equal(string.Empty, c.System.ToggleHotkey);
        Assert.Equal(string.Empty, c.System.PauseHotkey);
        Assert.Equal(string.Empty, c.System.SettingsHotkey);
    }

    [Fact]
    public void Normalize_AllowsEmptyHotkeysToDisableActions()
    {
        var c = AppConfig.CreateDefault();
        c.System.ToggleHotkey = "";
        c.System.PauseHotkey = "   ";
        c.System.SettingsHotkey = "Ctrl+Shift+S ";

        c.Normalize();

        Assert.Equal(string.Empty, c.System.ToggleHotkey);
        Assert.Equal(string.Empty, c.System.PauseHotkey);
        Assert.Equal("Ctrl+Shift+S", c.System.SettingsHotkey);
    }

    [Fact]
    public void Normalize_RepairsNullSectionsAndLists()
    {
        var c = new AppConfig
        {
            Appearance = null!,
            Animation = null!,
            Layout = null!,
            Lyrics = null!,
            System = null!,
        };

        c.Normalize();

        Assert.NotNull(c.Appearance);
        Assert.NotNull(c.Animation);
        Assert.NotNull(c.Layout);
        Assert.NotNull(c.Lyrics);
        Assert.NotNull(c.System);
        Assert.Empty(c.Layout.Monitors);
        Assert.Empty(c.Appearance.CustomPalette);
        Assert.Equal(28, c.Appearance.FontSize);
    }

    [Fact]
    public void Normalize_TruncatesCustomPaletteToTheFirstSixteenColors()
    {
        var c = AppConfig.CreateDefault();
        c.Appearance.CustomPalette = Enumerable.Range(0, 20)
            .Select(i => $"#{i:X2}{i:X2}{i:X2}")
            .ToList();
        var expected = c.Appearance.CustomPalette.Take(16).ToList();

        c.Normalize();

        Assert.Equal(expected, c.Appearance.CustomPalette);
        Assert.Equal(expected, c.Clone().Appearance.CustomPalette);
    }

    [Fact]
    public void Clone_IsDeepCopy()
    {
        var original = AppConfig.CreateDefault();
        original.Appearance.FontSize = 72;
        original.Layout.Monitors.Add("DISPLAY1");
        original.Appearance.CustomPalette.Add("#112233");

        var clone = original.Clone();

        Assert.NotSame(original, clone);
        Assert.NotSame(original.Appearance, clone.Appearance);
        Assert.NotSame(original.Animation, clone.Animation);
        Assert.NotSame(original.Layout, clone.Layout);
        Assert.NotSame(original.Lyrics, clone.Lyrics);
        Assert.NotSame(original.System, clone.System);
        Assert.Equal(72, clone.Appearance.FontSize);

        clone.Appearance.FontSize = 20;
        clone.Layout.Monitors.Add("DISPLAY2");
        clone.Appearance.CustomPalette.Add("#445566");

        Assert.Equal(72, original.Appearance.FontSize);
        Assert.Single(original.Layout.Monitors);
        Assert.Single(original.Appearance.CustomPalette);
    }

    [Fact]
    public void Defaults_IncludeMotionAndTaskbarFields()
    {
        var config = AppConfig.CreateDefault();
        Assert.Equal(5, config.Animation.FloatAmplitude);
        Assert.Equal(1.2, config.Animation.FloatSpeed);
        Assert.Equal(0, config.Animation.ShakeAmplitude);
        Assert.Equal(MotionMode.PerCharacter, config.Animation.MotionMode);
        Assert.Equal(ExitEffect.Scatter, config.Animation.ExitEffect);
        Assert.Equal(
            new[] { ExitEffect.Scatter, ExitEffect.ReversePerCharacter, ExitEffect.Dust },
            config.Animation.ExitEffects);
        Assert.True(config.System.ShowTaskbarWidget);
    }

    [Fact]
    public void Defaults_EnableNeteaseMemoryClock()
    {
        Assert.True(AppConfig.CreateDefault().System.NeteaseMemoryClock);
    }

    [Fact]
    public void SerializedConfig_DoesNotIncludeWordWipeEnabled()
    {
        var json = ConfigStore.Serialize(AppConfig.CreateDefault());

        Assert.DoesNotContain("wordWipeEnabled", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LegacyJson_WithWordWipeEnabled_DeserializesWithoutThrowing()
    {
        const string json = """
            { "lyrics": { "wordWipeEnabled": true, "showTranslation": true } }
            """;

        var config = JsonSerializer.Deserialize<AppConfig>(
            json,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        config.Normalize();

        Assert.True(config.Lyrics.ShowTranslation);
    }

    [Fact]
    public void SerializedConfig_DoesNotIncludeColorGlow()
    {
        var json = ConfigStore.Serialize(AppConfig.CreateDefault());

        Assert.DoesNotContain("colorGlow", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LegacyJson_WithColorGlow_DeserializesWithoutThrowingAndKeepsOtherFields()
    {
        const string json = """
            { "animation": { "colorGlow": false, "elastic": false }, "appearance": { "opacity": 0.7 } }
            """;

        var config = JsonSerializer.Deserialize<AppConfig>(
            json,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        config.Normalize();

        Assert.False(config.Animation.Elastic);
        Assert.Equal(0.7, config.Appearance.Opacity);
    }

    [Fact]
    public void Normalize_PreservesSavedGlowStrengthZero_InsteadOfMigratingToDefault()
    {
        const string json = """
            { "appearance": { "glowStrength": 0 } }
            """;

        var config = JsonSerializer.Deserialize<AppConfig>(
            json,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        config.Normalize();

        Assert.Equal(0, config.Appearance.GlowStrength);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(2, 1)]
    public void Normalize_ClampsGlowStrengthToZeroOne(double raw, double clamped)
    {
        var config = AppConfig.CreateDefault();
        config.Appearance.GlowStrength = raw;

        config.Normalize();

        Assert.Equal(clamped, config.Appearance.GlowStrength);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Clone_CopiesNeteaseMemoryClockFlag(bool enabled)
    {
        var config = AppConfig.CreateDefault();
        config.System.NeteaseMemoryClock = enabled;

        Assert.Equal(enabled, config.Clone().System.NeteaseMemoryClock);
    }

    [Fact]
    public void Normalize_PreservesNeteaseMemoryClockSwitch()
    {
        var config = AppConfig.CreateDefault();
        config.System.NeteaseMemoryClock = false;

        config.Normalize();

        Assert.False(config.System.NeteaseMemoryClock);
    }

    [Fact]
    public void Normalize_ClampsMotionFields()
    {
        var config = new AppConfig();
        config.Animation.FloatAmplitude = 20;
        config.Animation.FloatSpeed = 0;
        config.Animation.ShakeAmplitude = 9;
        config.Animation.MotionMode = (MotionMode)99;
        config.Animation.ExitEffect = (ExitEffect)99;

        config.Normalize();

        Assert.Equal(16, config.Animation.FloatAmplitude);
        Assert.Equal(0.2, config.Animation.FloatSpeed);
        Assert.Equal(8, config.Animation.ShakeAmplitude);
        Assert.Equal(MotionMode.WholeLine, config.Animation.MotionMode);
        Assert.Equal(ExitEffect.Scatter, config.Animation.ExitEffect);
    }

    [Fact]
    public void Clone_CopiesTaskbarAndMotionFields()
    {
        var config = new AppConfig();
        config.Animation.MotionMode = MotionMode.PerCharacter;
        config.Animation.ExitEffect = ExitEffect.Dust;
        config.System.ShowTaskbarWidget = false;

        var clone = config.Clone();

        Assert.Equal(MotionMode.PerCharacter, clone.Animation.MotionMode);
        Assert.Equal(ExitEffect.Dust, clone.Animation.ExitEffect);
        Assert.False(clone.System.ShowTaskbarWidget);
    }

    [Fact]
    public void LegacyJson_MissingMotionAndTaskbarFields_FallBackToDefaults()
    {
        const string json = """
            { "animation": { "speedMultiplier": 1.5 }, "system": { "autoStart": true } }
            """;
        var config = JsonSerializer.Deserialize<AppConfig>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        config.Normalize();

        Assert.Equal(1.5, config.Animation.SpeedMultiplier);
        Assert.Equal(5, config.Animation.FloatAmplitude);
        Assert.Equal(1.2, config.Animation.FloatSpeed);
        Assert.Equal(0, config.Animation.ShakeAmplitude);
        Assert.Equal(MotionMode.PerCharacter, config.Animation.MotionMode);
        Assert.Equal(ExitEffect.Scatter, config.Animation.ExitEffect);
        Assert.True(config.System.ShowTaskbarWidget);
        Assert.True(config.Animation.Perspective3D);
        Assert.Equal(30, config.Animation.PerspectiveYawMax);
    }

    [Fact]
    public void Defaults_IncludePerspectiveSettings()
    {
        var config = AppConfig.CreateDefault();
        Assert.True(config.Animation.Perspective3D);
        Assert.False(config.Animation.PerspectiveParallax);
        Assert.Equal(0.3, config.Animation.PerspectiveParallaxAmount);
        Assert.Equal(30, config.Animation.PerspectiveYawMax);
        Assert.Equal(20, config.Animation.PerspectivePitchMax);
        Assert.Equal(15, config.Animation.PerspectiveRollMax);
        Assert.Equal(1, config.Animation.PerspectiveStrength);
    }

    [Theory]
    [InlineData(0.05, 0.1)]
    [InlineData(0.1, 0.1)]
    [InlineData(0.65, 0.65)]
    [InlineData(1.0, 1.0)]
    [InlineData(1.5, 1.0)]
    public void Normalize_ClampsPerspectiveParallaxAmount(double input, double expected)
    {
        var config = AppConfig.CreateDefault();
        config.Animation.PerspectiveParallaxAmount = input;

        config.Normalize();

        Assert.Equal(expected, config.Animation.PerspectiveParallaxAmount, 9);
    }

    [Fact]
    public void Normalize_NonFinitePerspectiveParallaxAmount_FallsBackToDefault()
    {
        var config = AppConfig.CreateDefault();
        config.Animation.PerspectiveParallaxAmount = double.NaN;

        config.Normalize();

        Assert.Equal(0.3, config.Animation.PerspectiveParallaxAmount, 9);
    }

    [Fact]
    public void Clone_CopiesPerspectiveParallaxAmount()
    {
        var config = AppConfig.CreateDefault();
        config.Animation.PerspectiveParallaxAmount = 0.85;

        Assert.Equal(0.85, config.Clone().Animation.PerspectiveParallaxAmount, 9);
    }

    [Fact]
    public void LegacyJson_MissingPerspectiveParallaxAmount_DefaultsToThirtyPercent()
    {
        const string json = """
            { "animation": { "perspectiveParallax": true } }
            """;
        var config = JsonSerializer.Deserialize<AppConfig>(
            json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        config.Normalize();

        Assert.True(config.Animation.PerspectiveParallax);
        Assert.Equal(0.3, config.Animation.PerspectiveParallaxAmount, 9);
    }

    [Fact]
    public void PerspectiveParallaxAmount_PersistsThroughConfigSerialization()
    {
        var config = AppConfig.CreateDefault();
        config.Animation.PerspectiveParallax = true;
        config.Animation.PerspectiveParallaxAmount = 0.75;

        var json = ConfigStore.Serialize(config);
        Assert.Contains("\"perspectiveParallaxAmount\": 0.75", json);

        var reloaded = JsonSerializer.Deserialize<AppConfig>(
            json,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
            })!;
        reloaded.Normalize();

        Assert.Equal(0.75, reloaded.Animation.PerspectiveParallaxAmount, 9);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Normalize_PreservesPerspectiveParallaxSwitch(bool enabled)
    {
        var config = AppConfig.CreateDefault();
        config.Animation.PerspectiveParallax = enabled;

        config.Normalize();

        Assert.Equal(enabled, config.Animation.PerspectiveParallax);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Clone_CopiesPerspectiveParallaxFlag(bool enabled)
    {
        var config = AppConfig.CreateDefault();
        config.Animation.PerspectiveParallax = enabled;

        Assert.Equal(enabled, config.Clone().Animation.PerspectiveParallax);
    }

    [Fact]
    public void LegacyJson_MissingPerspectiveParallax_FallsBackToFalse()
    {
        const string json = """
            { "animation": { "perspective3D": true } }
            """;
        var config = JsonSerializer.Deserialize<AppConfig>(
            json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        config.Normalize();

        Assert.True(config.Animation.Perspective3D);
        Assert.False(config.Animation.PerspectiveParallax);
    }

    [Fact]
    public void PerspectiveParallax_PersistsThroughConfigSerialization()
    {
        var config = AppConfig.CreateDefault();
        config.Animation.PerspectiveParallax = true;

        var json = ConfigStore.Serialize(config);
        Assert.Contains("\"perspectiveParallax\": true", json);

        var reloaded = JsonSerializer.Deserialize<AppConfig>(
            json,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
            })!;
        reloaded.Normalize();

        Assert.True(reloaded.Animation.PerspectiveParallax);
    }

    [Fact]
    public void Normalize_ClampsPerspectiveSettings()
    {
        var config = AppConfig.CreateDefault();
        config.Animation.PerspectiveYawMax = 99;
        config.Animation.PerspectivePitchMax = -1;
        config.Animation.PerspectiveRollMax = 99;
        config.Animation.PerspectiveStrength = 2;

        config.Normalize();

        Assert.Equal(60, config.Animation.PerspectiveYawMax);
        Assert.Equal(0, config.Animation.PerspectivePitchMax);
        Assert.Equal(20, config.Animation.PerspectiveRollMax);
        Assert.Equal(1, config.Animation.PerspectiveStrength);
    }

    [Fact]
    public void Clone_CopiesPerspectiveSettings()
    {
        var config = new AppConfig();
        config.Animation.Perspective3D = false;
        config.Animation.PerspectiveYawMax = 12;
        config.Animation.PerspectivePitchMax = 7;
        config.Animation.PerspectiveRollMax = 3;
        config.Animation.PerspectiveStrength = 0.4;

        var clone = config.Clone();

        Assert.False(clone.Animation.Perspective3D);
        Assert.Equal(12, clone.Animation.PerspectiveYawMax);
        Assert.Equal(7, clone.Animation.PerspectivePitchMax);
        Assert.Equal(3, clone.Animation.PerspectiveRollMax);
        Assert.Equal(0.4, clone.Animation.PerspectiveStrength);
    }

    [Fact]
    public void OldConfigWithRemovedFields_StillLoads()
    {
        const string json = """
            {"lyrics":{"splitMode":"word"},"animation":{"perspectiveDirection":"leftFarRightNear","elastic":false}}
            """;
        var config = JsonSerializer.Deserialize<AppConfig>(
            json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        config.Normalize();

        Assert.False(config.Animation.Elastic);
    }

    [Fact]
    public void LegacyJson_OldDepthFields_KeepPerspectiveDefaults()
    {
        const string json = """
            { "animation": { "depthStrength": 0.2, "depthDirection": "leftFarRightNear" } }
            """;
        var config = JsonSerializer.Deserialize<AppConfig>(
            json, new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                Converters = { new JsonStringEnumConverter() },
            })!;

        config.Normalize();

        Assert.True(config.Animation.Perspective3D);
        Assert.Equal(30, config.Animation.PerspectiveYawMax);
        Assert.Equal(1, config.Animation.PerspectiveStrength);
    }

    [Fact]
    public void Defaults_UseWholeLineFontSizeVariationMode()
    {
        var config = AppConfig.CreateDefault();

        Assert.Equal(FontSizeVariationMode.WholeLine, config.Appearance.FontSizeVariationMode);
    }

    [Fact]
    public void Clone_CopiesFontSizeVariationMode()
    {
        var config = new AppConfig();
        config.Appearance.FontSizeVariationMode = FontSizeVariationMode.PerCharacter;

        var clone = config.Clone();

        Assert.Equal(FontSizeVariationMode.PerCharacter, clone.Appearance.FontSizeVariationMode);
    }

    [Fact]
    public void Normalize_FallsBackToWholeLineForUndefinedFontSizeVariationMode()
    {
        var config = new AppConfig();
        config.Appearance.FontSizeVariationMode = (FontSizeVariationMode)99;

        config.Normalize();

        Assert.Equal(FontSizeVariationMode.WholeLine, config.Appearance.FontSizeVariationMode);
    }

    [Fact]
    public void SerializedConfig_DoesNotIncludeHideOnFullscreen()
    {
        var json = ConfigStore.Serialize(AppConfig.CreateDefault());

        Assert.DoesNotContain("hideOnFullscreen", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Defaults_IncludeGlitchSettings()
    {
        var c = AppConfig.CreateDefault();

        Assert.False(c.Animation.GlitchBurst);
        Assert.False(c.Animation.GlitchPersistent);
        Assert.Equal(0.5, c.Animation.GlitchIntensity);
        Assert.Equal(7, c.Animation.GlitchIntervalSeconds);
        Assert.DoesNotContain(ExitEffect.GlitchRgbSplit, c.Animation.ExitEffects);
        Assert.DoesNotContain(ExitEffect.GlitchSlice, c.Animation.ExitEffects);
        Assert.DoesNotContain(ExitEffect.GlitchStatic, c.Animation.ExitEffects);
    }

    [Fact]
    public void Normalize_ClampsGlitchSettingsAndKeepsGlitchExits()
    {
        var c = AppConfig.CreateDefault();
        c.Animation.GlitchIntensity = 5;
        c.Animation.GlitchIntervalSeconds = 0;
        c.Animation.ExitEffects =
            [ExitEffect.GlitchRgbSplit, ExitEffect.GlitchRgbSplit, ExitEffect.GlitchStatic];

        c.Normalize();

        Assert.Equal(1, c.Animation.GlitchIntensity);
        Assert.Equal(3, c.Animation.GlitchIntervalSeconds);
        Assert.Equal(
            new[] { ExitEffect.GlitchRgbSplit, ExitEffect.GlitchStatic },
            c.Animation.ExitEffects);
        Assert.Equal(ExitEffect.GlitchRgbSplit, c.Animation.ExitEffect);
    }

    [Fact]
    public void Clone_CopiesGlitchSettings()
    {
        var config = new AppConfig();
        config.Animation.GlitchBurst = true;
        config.Animation.GlitchPersistent = true;
        config.Animation.GlitchIntensity = 0.8;
        config.Animation.GlitchIntervalSeconds = 12;

        var clone = config.Clone();

        Assert.True(clone.Animation.GlitchBurst);
        Assert.True(clone.Animation.GlitchPersistent);
        Assert.Equal(0.8, clone.Animation.GlitchIntensity);
        Assert.Equal(12, clone.Animation.GlitchIntervalSeconds);
    }

    [Fact]
    public void DeserializedLegacyConfig_GetsGlitchDefaults()
    {
        const string json = """
            {"animation":{"elastic":false},"lyrics":{"showTranslation":true}}
            """;

        var config = JsonSerializer.Deserialize<AppConfig>(
            json,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        config.Normalize();

        Assert.False(config.Animation.Elastic);
        Assert.False(config.Animation.GlitchBurst);
        Assert.False(config.Animation.GlitchPersistent);
        Assert.Equal(0.5, config.Animation.GlitchIntensity);
        Assert.Equal(7, config.Animation.GlitchIntervalSeconds);
    }

    [Fact]
    public void GlitchExitEffects_RoundTripThroughJson()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() },
        };
        var config = AppConfig.CreateDefault();
        config.Animation.ExitEffects =
            [ExitEffect.GlitchRgbSplit, ExitEffect.GlitchSlice, ExitEffect.GlitchStatic];

        var json = JsonSerializer.Serialize(config, options);
        var roundTripped = JsonSerializer.Deserialize<AppConfig>(json, options)!;

        Assert.Equal(config.Animation.ExitEffects, roundTripped.Animation.ExitEffects);
    }

    [Fact]
    public void LegacyJson_WithHideOnFullscreen_DeserializesWithoutThrowing()
    {
        const string json = """
            { "system": { "hideOnFullscreen": true, "autoStart": true } }
            """;

        var config = JsonSerializer.Deserialize<AppConfig>(
            json,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        config.Normalize();

        Assert.True(config.System.AutoStart);
    }

    [Fact]
    public void Defaults_MusicReactiveIsOffAtTenPercent()
    {
        var c = AppConfig.CreateDefault();
        Assert.False(c.Animation.MusicReactiveEnabled);
        Assert.Equal(0.1, c.Animation.MusicReactiveIntensity);
    }

    [Fact]
    public void Normalize_ClampsMusicReactiveIntensityToThirtyPercent()
    {
        var c = AppConfig.CreateDefault();
        c.Animation.MusicReactiveIntensity = 5;
        c.Normalize();
        Assert.Equal(0.3, c.Animation.MusicReactiveIntensity);

        c.Animation.MusicReactiveIntensity = -1;
        c.Normalize();
        Assert.Equal(0, c.Animation.MusicReactiveIntensity);
    }

    [Fact]
    public void Clone_CopiesMusicReactiveFields()
    {
        var c = AppConfig.CreateDefault();
        c.Animation.MusicReactiveEnabled = true;
        c.Animation.MusicReactiveIntensity = 0.22;

        var clone = c.Clone();

        Assert.True(clone.Animation.MusicReactiveEnabled);
        Assert.Equal(0.22, clone.Animation.MusicReactiveIntensity);
    }

    [Fact]
    public void Defaults_HaveNoGlitchComponents()
    {
        var c = AppConfig.CreateDefault();
        Assert.Empty(c.Animation.GlitchBurstEffects);
        Assert.Empty(c.Animation.GlitchPersistentEffects);
    }

    [Fact]
    public void Normalize_FiltersDedupesAndOrdersGlitchComponents()
    {
        var c = AppConfig.CreateDefault();
        c.Animation.GlitchBurstEffects =
            [GlitchBurstEffect.Slice, (GlitchBurstEffect)99, GlitchBurstEffect.Slice, GlitchBurstEffect.RgbSplit];

        c.Normalize();

        Assert.Equal(
            new[] { GlitchBurstEffect.RgbSplit, GlitchBurstEffect.Slice },
            c.Animation.GlitchBurstEffects);
    }

    [Fact]
    public void Normalize_MigratesLegacyGlitchSwitchesToAllComponents()
    {
        const string json = """
            {"animation":{"glitchBurst":true,"glitchPersistent":true}}
            """;
        var config = JsonSerializer.Deserialize<AppConfig>(
            json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

        config.Normalize();

        Assert.Equal(Enum.GetValues<GlitchBurstEffect>(), config.Animation.GlitchBurstEffects);
        Assert.Equal(Enum.GetValues<GlitchPersistentEffect>(), config.Animation.GlitchPersistentEffects);
        Assert.False(config.Animation.GlitchBurst);
        Assert.False(config.Animation.GlitchPersistent);
    }

    [Fact]
    public void Normalize_DoesNotReviveLegacySwitchesAfterTheListWasCleared()
    {
        var c = AppConfig.CreateDefault();
        c.Animation.GlitchBurst = true;
        c.Normalize();
        c.Animation.GlitchBurstEffects.Clear();

        c.Normalize();

        Assert.Empty(c.Animation.GlitchBurstEffects);
    }

    [Fact]
    public void Clone_DeepCopiesGlitchComponentLists()
    {
        var c = AppConfig.CreateDefault();
        c.Animation.GlitchBurstEffects = [GlitchBurstEffect.RgbSplit];

        var clone = c.Clone();
        clone.Animation.GlitchBurstEffects.Add(GlitchBurstEffect.Slice);

        Assert.Single(c.Animation.GlitchBurstEffects);
    }

    [Fact]
    public void Defaults_EnableLocalFirstThenNeteaseKugouLrclib()
    {
        var c = AppConfig.CreateDefault();

        Assert.Equal(
            [LyricsProviderIds.Local, LyricsProviderIds.Netease, LyricsProviderIds.Kugou, LyricsProviderIds.Lrclib],
            c.Lyrics.Providers);
    }

    [Fact]
    public void Normalize_NullProvidersFallsBackToDefault()
    {
        var c = AppConfig.CreateDefault();
        c.Lyrics.Providers = null!;

        c.Normalize();

        Assert.Equal(
            [LyricsProviderIds.Local, LyricsProviderIds.Netease, LyricsProviderIds.Kugou, LyricsProviderIds.Lrclib],
            c.Lyrics.Providers);
    }

    [Fact]
    public void Normalize_ExplicitEmptyProviderListIsPreserved()
    {
        var c = AppConfig.CreateDefault();
        c.Lyrics.Providers = [];

        c.Normalize();

        Assert.Empty(c.Lyrics.Providers);
    }

    [Fact]
    public void Normalize_DropsUnknownProviders_KeepsKnownAndDeduplicates()
    {
        var c = AppConfig.CreateDefault();
        c.Lyrics.Providers = ["qq", " kugou ", "netease", "QQ", "local", "lrclib", "netease"];

        c.Normalize();

        Assert.Equal(["qq", "kugou", "netease", "local", "lrclib"], c.Lyrics.Providers);
    }

    [Fact]
    public void Clone_DeepCopiesProviderList()
    {
        var c = AppConfig.CreateDefault();
        c.Lyrics.Providers = ["qq", "netease"];

        var clone = c.Clone();
        clone.Lyrics.Providers.Add("qq");

        Assert.Equal(["qq", "netease"], c.Lyrics.Providers);
    }

    [Fact]
    public void Defaults_UseStandardGlyphMaterialAtHalfStrength()
    {
        var appearance = AppConfig.CreateDefault().Appearance;

        Assert.Equal(GlyphMaterial.Standard, appearance.Material);
        Assert.Equal(0.5, appearance.MaterialStrength);
    }

    [Fact]
    public void Normalize_FallsBackToStandardForUndefinedGlyphMaterial()
    {
        var c = AppConfig.CreateDefault();
        c.Appearance.Material = (GlyphMaterial)99;

        c.Normalize();

        Assert.Equal(GlyphMaterial.Standard, c.Appearance.Material);
    }

    [Theory]
    [InlineData(-0.5, 0)]
    [InlineData(1.5, 1)]
    [InlineData(0.8, 0.8)]
    public void Normalize_ClampsMaterialStrengthToZeroOne(double raw, double clamped)
    {
        var c = AppConfig.CreateDefault();
        c.Appearance.MaterialStrength = raw;

        c.Normalize();

        Assert.Equal(clamped, c.Appearance.MaterialStrength);
    }

    [Fact]
    public void Normalize_NonFiniteMaterialStrength_FallsBackToHalf()
    {
        var c = AppConfig.CreateDefault();
        c.Appearance.MaterialStrength = double.NaN;

        c.Normalize();

        Assert.Equal(0.5, c.Appearance.MaterialStrength);
    }

    [Theory]
    [InlineData(GlyphMaterial.Standard, 0.2)]
    [InlineData(GlyphMaterial.Acrylic, 0.9)]
    [InlineData(GlyphMaterial.Frosted, 0.6)]
    public void Clone_CopiesGlyphMaterialAndStrength(GlyphMaterial material, double strength)
    {
        var c = AppConfig.CreateDefault();
        c.Appearance.Material = material;
        c.Appearance.MaterialStrength = strength;

        var clone = c.Clone();

        Assert.Equal(material, clone.Appearance.Material);
        Assert.Equal(strength, clone.Appearance.MaterialStrength);

        clone.Appearance.MaterialStrength = 0.1;
        Assert.Equal(strength, c.Appearance.MaterialStrength);
    }

    [Fact]
    public void LegacyJson_MissingGlyphMaterialFallsBackToStandardAtHalfStrength()
    {
        const string json = """
            { "appearance": { "fontSize": 36 } }
            """;

        var config = JsonSerializer.Deserialize<AppConfig>(
            json,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        config.Normalize();

        Assert.Equal(GlyphMaterial.Standard, config.Appearance.Material);
        Assert.Equal(0.5, config.Appearance.MaterialStrength);
        Assert.Equal(36, config.Appearance.FontSize);
    }

    [Fact]
    public void Normalize_KeepsFrostedGlyphMaterial()
    {
        var c = AppConfig.CreateDefault();
        c.Appearance.Material = GlyphMaterial.Frosted;

        c.Normalize();

        Assert.Equal(GlyphMaterial.Frosted, c.Appearance.Material);
    }

    [Theory]
    [InlineData(GlyphMaterial.Acrylic, "acrylic", 0.75)]
    [InlineData(GlyphMaterial.Frosted, "frosted", 0.65)]
    public void GlyphMaterial_PersistsThroughConfigSerialization(GlyphMaterial material, string persistedName, double strength)
    {
        var config = AppConfig.CreateDefault();
        config.Appearance.Material = material;
        config.Appearance.MaterialStrength = strength;

        // Round-trip through the production store so the assertion pins the
        // real config file format.
        var store = new ConfigStore(Path.Combine(Path.GetTempPath(), $"fl-{Guid.NewGuid():N}.json"));
        store.Save(config);
        try
        {
            var json = File.ReadAllText(store.Path);
            Assert.Contains($"\"material\": \"{persistedName}\"", json);

            var reloaded = store.Load();
            Assert.Equal(material, reloaded.Appearance.Material);
            Assert.Equal(strength, reloaded.Appearance.MaterialStrength);
        }
        finally
        {
            File.Delete(store.Path);
        }
    }

    [Fact]
    public void Defaults_CoverTintIsOff()
    {
        Assert.False(AppConfig.CreateDefault().Appearance.CoverTint);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Normalize_KeepsCoverTintSwitch(bool value)
    {
        var c = AppConfig.CreateDefault();
        c.Appearance.CoverTint = value;

        c.Normalize();

        Assert.Equal(value, c.Appearance.CoverTint);
    }

    [Fact]
    public void Clone_CopiesCoverTintIndependently()
    {
        var c = AppConfig.CreateDefault();
        c.Appearance.CoverTint = true;

        var clone = c.Clone();

        Assert.True(clone.Appearance.CoverTint);
        clone.Appearance.CoverTint = false;
        Assert.True(c.Appearance.CoverTint);
    }

    [Fact]
    public void LegacyJson_MissingCoverTintFallsBackToOff()
    {
        const string json = """
            { "appearance": { "fontSize": 36 } }
            """;

        var config = JsonSerializer.Deserialize<AppConfig>(
            json,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        config.Normalize();

        Assert.False(config.Appearance.CoverTint);
        Assert.Equal(36, config.Appearance.FontSize);
    }

    [Fact]
    public void CoverTint_PersistsThroughConfigSerialization()
    {
        var config = AppConfig.CreateDefault();
        config.Appearance.CoverTint = true;

        // Round-trip through the production store so the assertion pins the
        // real config file format.
        var store = new ConfigStore(Path.Combine(Path.GetTempPath(), $"fl-{Guid.NewGuid():N}.json"));
        store.Save(config);
        try
        {
            var reloaded = store.Load();
            Assert.True(reloaded.Appearance.CoverTint);
        }
        finally
        {
            File.Delete(store.Path);
        }
    }
}
