using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Settings;

public enum SettingsStylePreset
{
    Clean,
    Floating,
    Glitch,
}

/// <summary>
/// Opinionated combinations of existing appearance and animation settings.
/// Applying a preset never touches playback, layout or system preferences.
/// </summary>
public static class SettingsStylePresets
{
    public static void Apply(AppConfig config, SettingsStylePreset preset)
    {
        ArgumentNullException.ThrowIfNull(config);

        switch (preset)
        {
            case SettingsStylePreset.Clean:
                config.Appearance = new AppearanceConfig
                {
                    FontFamily = "Microsoft YaHei UI",
                    FontSize = 32,
                    FontWeight = "SemiBold",
                    ColorMode = ColorMode.SingleColor,
                    SingleColor = "#FFFFFF",
                    OutlineEnabled = true,
                    OutlineColor = "#000000",
                    OutlineThickness = 0.8,
                    GlowStrength = 0,
                    FontSizeVariationMode = FontSizeVariationMode.Off,
                    FontSizeVariation = 0,
                };
                config.Animation = new AnimationConfig
                {
                    Elastic = false,
                    Rotate = false,
                    FlyIn = false,
                    ColorGlow = false,
                    SpeedMultiplier = 1,
                    JitterPixels = 0,
                    JitterDegrees = 0,
                    FadeOutMs = 350,
                    Perspective3D = false,
                    FloatAmplitude = 0,
                    FloatSpeed = 1,
                    ShakeAmplitude = 0,
                    MotionMode = MotionMode.WholeLine,
                    ExitEffect = ExitEffect.Fade,
                    ExitEffects = [ExitEffect.Fade],
                };
                break;

            case SettingsStylePreset.Floating:
                config.Appearance = new AppearanceConfig
                {
                    FontSize = 30,
                    OutlineColor = "#000000",
                    OutlineThickness = 0.65,
                    GlowStrength = 0.15,
                };
                config.Animation = new AnimationConfig();
                break;

            case SettingsStylePreset.Glitch:
                config.Appearance = new AppearanceConfig
                {
                    FontSize = 32,
                    FontWeight = "Bold",
                    ColorMode = ColorMode.RandomColor,
                    Palette = PalettePreset.Neon,
                    OutlineColor = "#101018",
                    OutlineThickness = 0.6,
                    GlowStrength = 0.35,
                    FontSizeVariationMode = FontSizeVariationMode.PerCharacter,
                    FontSizeVariation = 0.18,
                };
                config.Animation = new AnimationConfig
                {
                    SpeedMultiplier = 1.1,
                    JitterPixels = 3,
                    JitterDegrees = 4,
                    FadeOutMs = 500,
                    FloatAmplitude = 3,
                    ShakeAmplitude = 1,
                    MotionMode = MotionMode.PerCharacter,
                    ExitEffect = ExitEffect.GlitchRgbSplit,
                    ExitEffects =
                    [
                        ExitEffect.GlitchRgbSplit,
                        ExitEffect.GlitchSlice,
                        ExitEffect.GlitchStatic,
                    ],
                    GlitchBurst = true,
                    GlitchPersistent = false,
                    GlitchIntensity = 0.35,
                    GlitchIntervalSeconds = 6,
                };
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(preset), preset, null);
        }

        config.Normalize();
    }
}
