using FloatingLyrics.App.Settings;
using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Tests.Settings;

public class SettingsStylePresetsTests
{
    [Theory]
    [InlineData(SettingsStylePreset.Clean)]
    [InlineData(SettingsStylePreset.Floating)]
    [InlineData(SettingsStylePreset.Glitch)]
    public void Apply_PreservesPlaybackLayoutAndSystem(SettingsStylePreset preset)
    {
        var config = new AppConfig
        {
            Lyrics =
            {
                SplitMode = LyricSplitMode.Word,
                ShowTranslation = true,
                SyncOffsetSeconds = 1.5,
            },
            Layout =
            {
                MaxVisibleLines = 4,
                Monitors = ["DISPLAY2"],
            },
            System =
            {
                FollowAnyPlayer = true,
                ShowTaskbarWidget = false,
                ToggleHotkey = "Ctrl+Alt+L",
            },
        };

        SettingsStylePresets.Apply(config, preset);

        Assert.Equal(LyricSplitMode.Word, config.Lyrics.SplitMode);
        Assert.True(config.Lyrics.ShowTranslation);
        Assert.Equal(1.5, config.Lyrics.SyncOffsetSeconds);
        Assert.Equal(4, config.Layout.MaxVisibleLines);
        Assert.Equal(["DISPLAY2"], config.Layout.Monitors);
        Assert.True(config.System.FollowAnyPlayer);
        Assert.False(config.System.ShowTaskbarWidget);
        Assert.Equal("Ctrl+Alt+L", config.System.ToggleHotkey);
    }

    [Fact]
    public void Clean_DisablesDistractingMotionAndRandomSize()
    {
        var config = new AppConfig();

        SettingsStylePresets.Apply(config, SettingsStylePreset.Clean);

        Assert.Equal(FontSizeVariationMode.Off, config.Appearance.FontSizeVariationMode);
        Assert.False(config.Animation.Perspective3D);
        Assert.Equal(0, config.Animation.JitterPixels);
        Assert.Equal(0, config.Animation.JitterDegrees);
        Assert.Equal(0, config.Animation.FloatAmplitude);
        Assert.Equal([ExitEffect.Fade], config.Animation.ExitEffects);
    }

    [Fact]
    public void Glitch_UsesRandomPaletteAndGlitchExitEffects()
    {
        var config = new AppConfig();

        SettingsStylePresets.Apply(config, SettingsStylePreset.Glitch);

        Assert.Equal(ColorMode.RandomColor, config.Appearance.ColorMode);
        Assert.True(config.Animation.GlitchBurst);
        Assert.Equal(3, config.Animation.ExitEffects.Count);
        Assert.All(config.Animation.ExitEffects, effect =>
            Assert.True(effect is ExitEffect.GlitchRgbSplit or ExitEffect.GlitchSlice or ExitEffect.GlitchStatic));
    }
}
