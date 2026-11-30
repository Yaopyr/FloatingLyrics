using FloatingLyrics.App.Settings.Pages;
using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// Locks down which fields each page's "恢复默认" owns. Sections shared by two
/// pages (Lyrics: 播放/外观, System: 播放/布局/系统) must keep the fields owned by
/// the other page.
/// </summary>
public class SettingsResetScopesTests
{
    [Fact]
    public void ResetPlayback_RestoresOnlySyncOffsetAndFollowAnyPlayer()
    {
        var config = new AppConfig
        {
            Lyrics =
            {
                SyncOffsetSeconds = 2.5,
                SplitMode = LyricSplitMode.Word,
                ShowTranslation = true,
            },
            System =
            {
                FollowAnyPlayer = true,
                HideOnFullscreen = false,
                ShowTaskbarWidget = false,
            },
            Appearance = { FontSize = 40 },
        };

        SettingsResetScopes.ResetPlayback(config);

        Assert.Equal(0.5, config.Lyrics.SyncOffsetSeconds);
        Assert.False(config.System.FollowAnyPlayer);
        Assert.Equal(LyricSplitMode.Word, config.Lyrics.SplitMode);
        Assert.True(config.Lyrics.ShowTranslation);
        Assert.False(config.System.HideOnFullscreen);
        Assert.False(config.System.ShowTaskbarWidget);
        Assert.Equal(40, config.Appearance.FontSize);
    }

    [Fact]
    public void ResetAppearance_RestoresAppearanceAndItsLyricsFields()
    {
        var config = new AppConfig
        {
            Appearance =
            {
                FontFamily = "Arial",
                FontSize = 40,
                FontWeight = "Bold",
                Opacity = 0.5,
                ColorMode = ColorMode.RandomColor,
                Palette = PalettePreset.Warm,
                SingleColor = "#123456",
                OutlineEnabled = false,
                OutlineColor = "#654321",
                OutlineThickness = 3,
                GlowStrength = 0.5,
                FontSizeVariation = 0.1,
            },
            Lyrics =
            {
                SyncOffsetSeconds = 2.5,
                SplitMode = LyricSplitMode.Word,
                ShowTranslation = true,
            },
            Animation = { SpeedMultiplier = 1.5 },
            System = { HideOnFullscreen = false },
        };

        SettingsResetScopes.ResetAppearance(config);

        var expected = new AppearanceConfig();
        Assert.Equal(expected.FontFamily, config.Appearance.FontFamily);
        Assert.Equal(expected.FontSize, config.Appearance.FontSize);
        Assert.Equal(expected.FontWeight, config.Appearance.FontWeight);
        Assert.Equal(expected.Opacity, config.Appearance.Opacity);
        Assert.Equal(expected.ColorMode, config.Appearance.ColorMode);
        Assert.Equal(expected.Palette, config.Appearance.Palette);
        Assert.Equal(expected.SingleColor, config.Appearance.SingleColor);
        Assert.Equal(expected.OutlineEnabled, config.Appearance.OutlineEnabled);
        Assert.Equal(expected.OutlineColor, config.Appearance.OutlineColor);
        Assert.Equal(expected.OutlineThickness, config.Appearance.OutlineThickness);
        Assert.Equal(expected.GlowStrength, config.Appearance.GlowStrength);
        Assert.Equal(expected.FontSizeVariation, config.Appearance.FontSizeVariation);

        Assert.Equal(LyricSplitMode.Character, config.Lyrics.SplitMode);
        Assert.False(config.Lyrics.ShowTranslation);
        Assert.Equal(2.5, config.Lyrics.SyncOffsetSeconds);
        Assert.Equal(1.5, config.Animation.SpeedMultiplier);
        Assert.False(config.System.HideOnFullscreen);
    }

    [Fact]
    public void ResetAnimation_RestoresOnlyTheAnimationSection()
    {
        var config = new AppConfig
        {
            Animation =
            {
                SpeedMultiplier = 1.5,
                Perspective3D = false,
                ExitEffect = ExitEffect.Fade,
                ExitEffects = [ExitEffect.Fade],
            },
            Appearance = { FontSize = 40 },
            Lyrics = { SyncOffsetSeconds = 2.5 },
            System = { ShowTaskbarWidget = false },
        };

        SettingsResetScopes.ResetAnimation(config);

        var expected = new AnimationConfig();
        Assert.Equal(expected.SpeedMultiplier, config.Animation.SpeedMultiplier);
        Assert.True(config.Animation.Perspective3D);
        Assert.Equal(expected.ExitEffect, config.Animation.ExitEffect);
        Assert.Equal(expected.ExitEffects, config.Animation.ExitEffects);
        Assert.Equal(40, config.Appearance.FontSize);
        Assert.Equal(2.5, config.Lyrics.SyncOffsetSeconds);
        Assert.False(config.System.ShowTaskbarWidget);
    }

    [Fact]
    public void ResetLayout_RestoresLayoutAndOnlyTheTaskbarFlag()
    {
        var config = new AppConfig
        {
            Layout =
            {
                MaxVisibleLines = 4,
                Margin = 20,
                Gap = 10,
                MaxWidthRatio = 0.8,
                AvoidOverlap = false,
                Monitors = ["DISPLAY2"],
            },
            System =
            {
                ShowTaskbarWidget = false,
                HideOnFullscreen = false,
                FollowAnyPlayer = true,
                ToggleHotkey = "Ctrl+Alt+L",
            },
        };

        SettingsResetScopes.ResetLayout(config);

        var expected = new LayoutConfig();
        Assert.Equal(expected.MaxVisibleLines, config.Layout.MaxVisibleLines);
        Assert.Equal(expected.Margin, config.Layout.Margin);
        Assert.Equal(expected.Gap, config.Layout.Gap);
        Assert.Equal(expected.MaxWidthRatio, config.Layout.MaxWidthRatio);
        Assert.Equal(expected.AvoidOverlap, config.Layout.AvoidOverlap);
        Assert.Empty(config.Layout.Monitors);

        Assert.True(config.System.ShowTaskbarWidget);
        Assert.False(config.System.HideOnFullscreen);
        Assert.True(config.System.FollowAnyPlayer);
        Assert.Equal("Ctrl+Alt+L", config.System.ToggleHotkey);
    }

    [Fact]
    public void ResetSystem_RestoresSystemExceptFieldsOwnedByOtherPages()
    {
        var config = new AppConfig
        {
            System =
            {
                HideOnFullscreen = false,
                AutoStart = true,
                FollowAnyPlayer = true,
                ShowTaskbarWidget = false,
                ToggleHotkey = "Ctrl+Alt+1",
                PauseHotkey = "Ctrl+Alt+2",
                SettingsHotkey = "Ctrl+Alt+3",
            },
            Layout = { MaxVisibleLines = 4 },
            Lyrics = { SyncOffsetSeconds = 2.5 },
        };

        SettingsResetScopes.ResetSystem(config);

        var expected = new SystemConfig();
        Assert.Equal(expected.HideOnFullscreen, config.System.HideOnFullscreen);
        Assert.Equal(expected.AutoStart, config.System.AutoStart);
        Assert.Equal(expected.ToggleHotkey, config.System.ToggleHotkey);
        Assert.Equal(expected.PauseHotkey, config.System.PauseHotkey);
        Assert.Equal(expected.SettingsHotkey, config.System.SettingsHotkey);

        // FollowAnyPlayer is reset from 播放; ShowTaskbarWidget from 布局.
        Assert.True(config.System.FollowAnyPlayer);
        Assert.False(config.System.ShowTaskbarWidget);
        Assert.Equal(4, config.Layout.MaxVisibleLines);
        Assert.Equal(2.5, config.Lyrics.SyncOffsetSeconds);
    }
}
