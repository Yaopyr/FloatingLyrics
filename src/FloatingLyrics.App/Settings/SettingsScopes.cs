using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Settings;

/// <summary>UI sections that own a "restore defaults" action.</summary>
internal enum SettingsScope
{
    Appearance,
    Animation,
    Layout,
    System,
    Lyrics,
}

/// <summary>
/// Reset whitelists from design doc section 14: a scope restores exactly the
/// settings its UI section shows and nothing else. Values are copied field by
/// field from a fresh default instance, because several fields live in a config
/// section that another scope also touches: <c>Animation.ColorGlow</c> is shown
/// in the appearance section, and <c>Lyrics.SyncOffsetSeconds</c> shares
/// <see cref="LyricConfig"/> with the appearance-owned translation toggle.
/// </summary>
internal static class SettingsScopes
{
    /// <summary>Restores the fields of one scope; every other field is left as is.</summary>
    public static void Reset(SettingsScope scope, AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var defaults = AppConfig.CreateDefault();
        switch (scope)
        {
            case SettingsScope.Appearance:
                ResetAppearance(config, defaults);
                break;
            case SettingsScope.Animation:
                ResetAnimation(config, defaults);
                break;
            case SettingsScope.Layout:
                ResetLayout(config, defaults);
                break;
            case SettingsScope.System:
                ResetSystem(config, defaults);
                break;
            case SettingsScope.Lyrics:
                ResetLyrics(config, defaults);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(scope), scope, "Unknown settings scope.");
        }
    }

    /// <summary>Restores all five scopes; backs the "restore defaults" menu entry.</summary>
    public static void ResetAll(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        foreach (var scope in Enum.GetValues<SettingsScope>())
        {
            Reset(scope, config);
        }

        // The provider list has no settings UI yet, but ResetAll still restores
        // its shipped default list rather than leaving a customized selection.
        var defaults = AppConfig.CreateDefault();
        config.Lyrics.Providers = [.. defaults.Lyrics.Providers];
    }

    private static void ResetAppearance(AppConfig config, AppConfig defaults)
    {
        var target = config.Appearance;
        var source = defaults.Appearance;

        target.FontFamily = source.FontFamily;
        target.FontSize = source.FontSize;
        target.FontWeight = source.FontWeight;
        target.Opacity = source.Opacity;
        target.ColorMode = source.ColorMode;
        target.Palette = source.Palette;
        target.SingleColor = source.SingleColor;
        target.CustomPalette = [.. source.CustomPalette];
        target.OutlineEnabled = source.OutlineEnabled;
        target.OutlineColor = source.OutlineColor;
        target.OutlineThickness = source.OutlineThickness;
        target.GlowStrength = source.GlowStrength;
        target.FontSizeVariation = source.FontSizeVariation;
        target.FontSizeVariationMode = source.FontSizeVariationMode;

        config.Lyrics.ShowTranslation = defaults.Lyrics.ShowTranslation;
        config.Lyrics.WordWipeEnabled = defaults.Lyrics.WordWipeEnabled;

        // ColorGlow is stored under Animation but shown in the appearance section.
        config.Animation.ColorGlow = defaults.Animation.ColorGlow;
    }

    private static void ResetAnimation(AppConfig config, AppConfig defaults)
    {
        var target = config.Animation;
        var source = defaults.Animation;

        // ColorGlow is deliberately skipped: the appearance scope owns it.
        target.Elastic = source.Elastic;
        target.Rotate = source.Rotate;
        target.FlyIn = source.FlyIn;
        target.SpeedMultiplier = source.SpeedMultiplier;
        target.JitterPixels = source.JitterPixels;
        target.JitterDegrees = source.JitterDegrees;
        target.FadeOutMs = source.FadeOutMs;
        target.Perspective3D = source.Perspective3D;
        target.PerspectiveYawMax = source.PerspectiveYawMax;
        target.PerspectivePitchMax = source.PerspectivePitchMax;
        target.PerspectiveRollMax = source.PerspectiveRollMax;
        target.PerspectiveStrength = source.PerspectiveStrength;
        target.FloatAmplitude = source.FloatAmplitude;
        target.FloatSpeed = source.FloatSpeed;
        target.ShakeAmplitude = source.ShakeAmplitude;
        target.MotionMode = source.MotionMode;
        target.ExitEffect = source.ExitEffect;
        target.ExitEffects = [.. source.ExitEffects];
        target.MusicReactiveEnabled = source.MusicReactiveEnabled;
        target.MusicReactiveIntensity = source.MusicReactiveIntensity;
        target.GlitchBurstEffects = [.. source.GlitchBurstEffects];
        target.GlitchPersistentEffects = [.. source.GlitchPersistentEffects];
        target.GlitchBurst = source.GlitchBurst;
        target.GlitchPersistent = source.GlitchPersistent;
        target.GlitchIntensity = source.GlitchIntensity;
        target.GlitchIntervalSeconds = source.GlitchIntervalSeconds;
    }

    private static void ResetLayout(AppConfig config, AppConfig defaults)
    {
        var target = config.Layout;
        var source = defaults.Layout;

        target.MaxVisibleLines = source.MaxVisibleLines;
        target.Margin = source.Margin;
        target.Gap = source.Gap;
        target.MaxWidthRatio = source.MaxWidthRatio;
        target.AvoidOverlap = source.AvoidOverlap;
        target.Monitors = [.. source.Monitors];
    }

    private static void ResetSystem(AppConfig config, AppConfig defaults)
    {
        var target = config.System;
        var source = defaults.System;

        target.AutoStart = source.AutoStart;
        target.ToggleHotkey = source.ToggleHotkey;
        target.PauseHotkey = source.PauseHotkey;
        target.SettingsHotkey = source.SettingsHotkey;
        target.ShowTaskbarWidget = source.ShowTaskbarWidget;
        target.FollowAnyPlayer = source.FollowAnyPlayer;
        target.NeteaseMemoryClock = source.NeteaseMemoryClock;
    }

    private static void ResetLyrics(AppConfig config, AppConfig defaults)
    {
        // ShowTranslation and WordWipeEnabled belong to the appearance scope.
        config.Lyrics.SyncOffsetSeconds = defaults.Lyrics.SyncOffsetSeconds;
    }
}
