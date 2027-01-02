using FloatingLyrics.Core.Lyrics;

namespace FloatingLyrics.Core.Config;

public enum ColorMode
{
    SingleColor,
    RandomColor,
    Gradient,
}

public enum PalettePreset
{
    Neon,
    Candy,
    Cool,
    Warm,
    Custom,
}

public enum MotionMode
{
    WholeLine,
    PerCharacter,
}

public enum FontSizeVariationMode
{
    Off,
    WholeLine,
    PerCharacter,
}

public enum ExitEffect
{
    Fade,
    Scatter,
    FloatUp,
    Shrink,
    ReversePerCharacter,
    Dust,
    GlitchRgbSplit,
    GlitchSlice,
    GlitchStatic,
}

public enum GlitchBurstEffect
{
    RgbSplit,
    Slice,
    Static,
    LineShift,
    OpacityDip,
}

public enum GlitchPersistentEffect
{
    RgbSplit,
    Scanline,
    Static,
}

/// <summary>
/// Glyph fill material (ADR-0014). Only the glyph fill layer changes; outline,
/// glow and the rest of the appearance settings are unaffected. Standard keeps
/// the plain opaque fill. Acrylic and Frosted turn the fill into real
/// host-backdrop glass when the runtime can composite it, and otherwise use
/// the clean baked material fallback (soft tinted/matte translucent fill,
/// directional top/left micro-highlight and light grain). Acrylic is the
/// clearer glass with a visible clear-coat sheen; Frosted has a heavier blur,
/// more matte haze/tint and almost no specular highlight.
/// </summary>
public enum GlyphMaterial
{
    Standard,
    Acrylic,
    Frosted,
}

public sealed class AppearanceConfig
{
    public const string DefaultFontFamily = "Yu Gothic";
    public const string DefaultFontWeight = "Medium";
    public const string DefaultOutlineColor = "#0000FF";
    public const string DefaultSingleColor = "#FFFFFF";

    /// <summary>Material strength used by new configs, 恢复默认 and NaN repair.</summary>
    public const double DefaultMaterialStrength = 0.5;

    /// <summary>
    /// The one 0–1 range for material strength: <see cref="AppConfig.Normalize"/>
    /// applies it to the stored config and the render side reuses it defensively
    /// for style records built outside a normalized config.
    /// </summary>
    public static double ClampMaterialStrength(double strength) => Math.Clamp(strength, 0, 1);

    public string FontFamily { get; set; } = DefaultFontFamily;

    public double FontSize { get; set; } = 28;

    public string FontWeight { get; set; } = DefaultFontWeight;

    public double Opacity { get; set; } = 1;

    public ColorMode ColorMode { get; set; } = ColorMode.SingleColor;

    public PalettePreset Palette { get; set; } = PalettePreset.Neon;

    public string SingleColor { get; set; } = DefaultSingleColor;

    public List<string> CustomPalette { get; set; } = [];

    public bool OutlineEnabled { get; set; } = true;

    public string OutlineColor { get; set; } = DefaultOutlineColor;

    public double OutlineThickness { get; set; } = 0.52;

    public double GlowStrength { get; set; } = 0.5;

    /// <summary>Glyph fill material; standard by default.</summary>
    public GlyphMaterial Material { get; set; } = GlyphMaterial.Standard;

    /// <summary>Material strength 0–1 (UI shows 0–100%); 0 equals Standard.</summary>
    public double MaterialStrength { get; set; } = DefaultMaterialStrength;

    /// <summary>
    /// 封面取色 (cover tinting): use the current track's cover palette as the
    /// glyph base fill instead of the manual colours. Falls back to the manual
    /// colours whenever no cover palette is available.
    /// </summary>
    public bool CoverTint { get; set; }

    public double FontSizeVariation { get; set; } = 0.2;

    public FontSizeVariationMode FontSizeVariationMode { get; set; } = FontSizeVariationMode.WholeLine;
}

public sealed class AnimationConfig
{
    public bool Elastic { get; set; } = true;

    public bool Rotate { get; set; } = true;

    public bool FlyIn { get; set; } = true;

    public double SpeedMultiplier { get; set; } = 1.2;

    public double JitterPixels { get; set; } = 3;

    public double JitterDegrees { get; set; } = 5;

    public int FadeOutMs { get; set; } = 600;

    public bool Perspective3D { get; set; } = true;

    public bool PerspectiveParallax { get; set; }

    /// <summary>
    /// Mouse parallax amount: 0.1–1.0 (10%–100% of the yaw/pitch slider limits).
    /// Missing from older config files, so it falls back to the 0.3 default.
    /// </summary>
    public double PerspectiveParallaxAmount { get; set; } = 0.3;

    public double PerspectiveYawMax { get; set; } = 30;

    public double PerspectivePitchMax { get; set; } = 20;

    public double PerspectiveRollMax { get; set; } = 15;

    public double PerspectiveStrength { get; set; } = 1;

    public double FloatAmplitude { get; set; } = 5;

    public double FloatSpeed { get; set; } = 1.2;

    public double ShakeAmplitude { get; set; }

    public MotionMode MotionMode { get; set; } = MotionMode.PerCharacter;

    public ExitEffect ExitEffect { get; set; } = ExitEffect.Scatter;

    /// <summary>Exit effects chosen in settings; one is picked at random per line.</summary>
    public List<ExitEffect> ExitEffects { get; set; } =
    [
        ExitEffect.Scatter,
        ExitEffect.ReversePerCharacter,
        ExitEffect.Dust,
    ];

    public bool MusicReactiveEnabled { get; set; }

    public double MusicReactiveIntensity { get; set; } = 0.1;

    /// <summary>Display-burst components; an empty list disables the burst.</summary>
    public List<GlitchBurstEffect> GlitchBurstEffects { get; set; } = [];

    /// <summary>Persistent glitch texture components; empty disables the texture.</summary>
    public List<GlitchPersistentEffect> GlitchPersistentEffects { get; set; } = [];

    // Legacy switches, kept only so old config files migrate in Normalize().
    public bool GlitchBurst { get; set; }

    public bool GlitchPersistent { get; set; }

    public double GlitchIntensity { get; set; } = 0.5;

    public double GlitchIntervalSeconds { get; set; } = 7;
}

public sealed class LayoutConfig
{
    public int MaxVisibleLines { get; set; } = 2;

    public double Margin { get; set; }

    public double Gap { get; set; }

    public double MaxWidthRatio { get; set; } = 0.3;

    public bool AvoidOverlap { get; set; } = true;

    public List<string> Monitors { get; set; } = [];
}

public sealed class LyricConfig
{
    public bool ShowTranslation { get; set; }

    public double SyncOffsetSeconds { get; set; }

    /// <summary>
    /// Enabled lyrics providers in priority order. A null list falls back to
    /// the shipped default; an explicit empty list means no provider is enabled.
    /// </summary>
    public List<string> Providers { get; set; } = [.. LyricsProviderIds.DefaultIds];
}

public sealed class SystemConfig
{
    // The shipped defaults leave the global hotkeys unassigned; users can set
    // them on the 快捷键 page without fighting a pre-registered combination.
    public const string DefaultToggleHotkey = "";
    public const string DefaultPauseHotkey = "";
    public const string DefaultSettingsHotkey = "";

    public bool FollowAnyPlayer { get; set; }

    public bool AutoStart { get; set; }

    public bool ShowTaskbarWidget { get; set; } = true;

    /// <summary>
    /// Enables the NetEase memory clock. When off, the app never opens the
    /// NetEase process; NetEase sessions fall back to safe no-progress mode
    /// instead of wall-clock free-run (ADR-0002).
    /// </summary>
    public bool NeteaseMemoryClock { get; set; } = true;

    public string ToggleHotkey { get; set; } = DefaultToggleHotkey;

    public string PauseHotkey { get; set; } = DefaultPauseHotkey;

    public string SettingsHotkey { get; set; } = DefaultSettingsHotkey;
}

public sealed class AppConfig
{
    public AppearanceConfig Appearance { get; set; } = new();

    public AnimationConfig Animation { get; set; } = new();

    public LayoutConfig Layout { get; set; } = new();

    public LyricConfig Lyrics { get; set; } = new();

    public SystemConfig System { get; set; } = new();

    public static AppConfig CreateDefault() => new();

    public AppConfig Clone() => new()
    {
        Appearance = new AppearanceConfig
        {
            FontFamily = Appearance.FontFamily,
            FontSize = Appearance.FontSize,
            FontWeight = Appearance.FontWeight,
            Opacity = Appearance.Opacity,
            ColorMode = Appearance.ColorMode,
            Palette = Appearance.Palette,
            SingleColor = Appearance.SingleColor,
            CustomPalette = [.. Appearance.CustomPalette],
            OutlineEnabled = Appearance.OutlineEnabled,
            OutlineColor = Appearance.OutlineColor,
            OutlineThickness = Appearance.OutlineThickness,
            GlowStrength = Appearance.GlowStrength,
            Material = Appearance.Material,
            MaterialStrength = Appearance.MaterialStrength,
            CoverTint = Appearance.CoverTint,
            FontSizeVariation = Appearance.FontSizeVariation,
            FontSizeVariationMode = Appearance.FontSizeVariationMode,
        },
        Animation = new AnimationConfig
        {
            Elastic = Animation.Elastic,
            Rotate = Animation.Rotate,
            FlyIn = Animation.FlyIn,
            SpeedMultiplier = Animation.SpeedMultiplier,
            JitterPixels = Animation.JitterPixels,
            JitterDegrees = Animation.JitterDegrees,
            FadeOutMs = Animation.FadeOutMs,
            Perspective3D = Animation.Perspective3D,
            PerspectiveParallax = Animation.PerspectiveParallax,
            PerspectiveParallaxAmount = Animation.PerspectiveParallaxAmount,
            PerspectiveYawMax = Animation.PerspectiveYawMax,
            PerspectivePitchMax = Animation.PerspectivePitchMax,
            PerspectiveRollMax = Animation.PerspectiveRollMax,
            PerspectiveStrength = Animation.PerspectiveStrength,
            FloatAmplitude = Animation.FloatAmplitude,
            FloatSpeed = Animation.FloatSpeed,
            ShakeAmplitude = Animation.ShakeAmplitude,
            MotionMode = Animation.MotionMode,
            ExitEffect = Animation.ExitEffect,
            ExitEffects = [.. Animation.ExitEffects],
            MusicReactiveEnabled = Animation.MusicReactiveEnabled,
            MusicReactiveIntensity = Animation.MusicReactiveIntensity,
            GlitchBurstEffects = [.. Animation.GlitchBurstEffects],
            GlitchPersistentEffects = [.. Animation.GlitchPersistentEffects],
            GlitchBurst = Animation.GlitchBurst,
            GlitchPersistent = Animation.GlitchPersistent,
            GlitchIntensity = Animation.GlitchIntensity,
            GlitchIntervalSeconds = Animation.GlitchIntervalSeconds,
        },
        Layout = new LayoutConfig
        {
            MaxVisibleLines = Layout.MaxVisibleLines,
            Margin = Layout.Margin,
            Gap = Layout.Gap,
            MaxWidthRatio = Layout.MaxWidthRatio,
            AvoidOverlap = Layout.AvoidOverlap,
            Monitors = [.. Layout.Monitors],
        },
        Lyrics = new LyricConfig
        {
            ShowTranslation = Lyrics.ShowTranslation,
            SyncOffsetSeconds = Lyrics.SyncOffsetSeconds,
            Providers = [.. Lyrics.Providers],
        },
        System = new SystemConfig
        {
            FollowAnyPlayer = System.FollowAnyPlayer,
            AutoStart = System.AutoStart,
            ShowTaskbarWidget = System.ShowTaskbarWidget,
            NeteaseMemoryClock = System.NeteaseMemoryClock,
            ToggleHotkey = System.ToggleHotkey,
            PauseHotkey = System.PauseHotkey,
            SettingsHotkey = System.SettingsHotkey,
        },
    };

    public void Normalize()
    {
        Appearance ??= new AppearanceConfig();
        Animation ??= new AnimationConfig();
        Layout ??= new LayoutConfig();
        Lyrics ??= new LyricConfig();
        System ??= new SystemConfig();

        var appearance = Appearance;
        appearance.FontFamily = NormalizeText(appearance.FontFamily, AppearanceConfig.DefaultFontFamily);
        appearance.FontSize = Math.Clamp(appearance.FontSize, 20, 160);
        appearance.FontWeight = NormalizeText(appearance.FontWeight, AppearanceConfig.DefaultFontWeight);
        appearance.Opacity = Math.Clamp(appearance.Opacity, 0.2, 1);
        if (!Enum.IsDefined(appearance.ColorMode))
        {
            appearance.ColorMode = ColorMode.RandomColor;
        }

        if (!Enum.IsDefined(appearance.Palette))
        {
            appearance.Palette = PalettePreset.Neon;
        }

        appearance.SingleColor = NormalizeColor(appearance.SingleColor, AppearanceConfig.DefaultSingleColor);
        appearance.CustomPalette = NormalizeColors(appearance.CustomPalette);
        appearance.OutlineColor = NormalizeColor(appearance.OutlineColor, AppearanceConfig.DefaultOutlineColor);
        appearance.OutlineThickness = Math.Max(0, appearance.OutlineThickness);
        appearance.GlowStrength = Math.Clamp(appearance.GlowStrength, 0, 1);
        if (!Enum.IsDefined(appearance.Material))
        {
            appearance.Material = GlyphMaterial.Standard;
        }

        if (double.IsNaN(appearance.MaterialStrength))
        {
            appearance.MaterialStrength = AppearanceConfig.DefaultMaterialStrength;
        }

        appearance.MaterialStrength = AppearanceConfig.ClampMaterialStrength(appearance.MaterialStrength);

        // CoverTint is a plain on/off switch with no range to clamp: a config
        // file without the field already deserializes to false (off), so there
        // is nothing to repair here and the loaded value is kept as is.
        appearance.FontSizeVariation = Math.Clamp(appearance.FontSizeVariation, 0, 0.3);
        if (!Enum.IsDefined(appearance.FontSizeVariationMode))
        {
            appearance.FontSizeVariationMode = FontSizeVariationMode.WholeLine;
        }

        var animation = Animation;
        animation.SpeedMultiplier = Math.Clamp(animation.SpeedMultiplier, 0.3, 2.0);
        animation.JitterPixels = Math.Clamp(animation.JitterPixels, 0, 8);
        animation.JitterDegrees = Math.Clamp(animation.JitterDegrees, 0, 10);
        animation.FadeOutMs = Math.Max(0, animation.FadeOutMs);

        // PerspectiveParallax is a plain on/off switch: there is no range to
        // clamp, and a config file without the field already deserializes to
        // false (off). Normalising it here keeps every perspective field
        // explicitly covered by Normalize while preserving the loaded value.
        animation.PerspectiveParallax = animation.PerspectiveParallax is true;
        if (double.IsNaN(animation.PerspectiveParallaxAmount))
        {
            animation.PerspectiveParallaxAmount = 0.3;
        }

        animation.PerspectiveParallaxAmount = Math.Clamp(animation.PerspectiveParallaxAmount, 0.1, 1);
        animation.PerspectiveYawMax = Math.Clamp(animation.PerspectiveYawMax, 0, 60);
        animation.PerspectivePitchMax = Math.Clamp(animation.PerspectivePitchMax, 0, 40);
        animation.PerspectiveRollMax = Math.Clamp(animation.PerspectiveRollMax, 0, 20);
        animation.PerspectiveStrength = Math.Clamp(animation.PerspectiveStrength, 0, 1);

        animation.FloatAmplitude = Math.Clamp(animation.FloatAmplitude, 0, 16);
        animation.FloatSpeed = Math.Clamp(animation.FloatSpeed, 0.2, 2.5);
        animation.ShakeAmplitude = Math.Clamp(animation.ShakeAmplitude, 0, 8);
        if (!Enum.IsDefined(animation.MotionMode))
        {
            animation.MotionMode = MotionMode.WholeLine;
        }

        // Older configs only store a single exit effect; seed the multi-select
        // list from it and keep the legacy field pointing at the first choice.
        animation.ExitEffects ??= [];
        var exitEffects = animation.ExitEffects
            .Where(effect => Enum.IsDefined(effect))
            .Distinct()
            .ToList();
        if (exitEffects.Count == 0)
        {
            exitEffects.Add(Enum.IsDefined(animation.ExitEffect)
                ? animation.ExitEffect
                : ExitEffect.Scatter);
        }

        animation.ExitEffects = exitEffects;
        animation.ExitEffect = exitEffects[0];
        animation.MusicReactiveIntensity = Math.Clamp(animation.MusicReactiveIntensity, 0, 0.3);

        animation.GlitchIntensity = Math.Clamp(animation.GlitchIntensity, 0, 1);
        animation.GlitchIntervalSeconds = Math.Clamp(animation.GlitchIntervalSeconds, 3, 15);

        // The component lists replace the legacy switches; a true legacy switch
        // with an empty list migrates to every component exactly once, then the
        // switch is cleared so a user who unchecks everything stays unchecked.
        animation.GlitchBurstEffects ??= [];
        animation.GlitchPersistentEffects ??= [];
        animation.GlitchBurstEffects = Enum.GetValues<GlitchBurstEffect>()
            .Where(animation.GlitchBurstEffects.Contains)
            .ToList();
        animation.GlitchPersistentEffects = Enum.GetValues<GlitchPersistentEffect>()
            .Where(animation.GlitchPersistentEffects.Contains)
            .ToList();
        if (animation.GlitchBurstEffects.Count == 0 && animation.GlitchBurst)
        {
            animation.GlitchBurstEffects = [.. Enum.GetValues<GlitchBurstEffect>()];
        }

        if (animation.GlitchPersistentEffects.Count == 0 && animation.GlitchPersistent)
        {
            animation.GlitchPersistentEffects = [.. Enum.GetValues<GlitchPersistentEffect>()];
        }

        animation.GlitchBurst = false;
        animation.GlitchPersistent = false;

        var layout = Layout;
        layout.MaxVisibleLines = Math.Clamp(layout.MaxVisibleLines, 1, 5);
        layout.Margin = Math.Max(0, layout.Margin);
        layout.Gap = Math.Max(0, layout.Gap);
        layout.MaxWidthRatio = Math.Clamp(layout.MaxWidthRatio, 0, 1);
        layout.Monitors = NormalizeTextList(layout.Monitors);

        var lyrics = Lyrics;
        lyrics.SyncOffsetSeconds = Math.Clamp(lyrics.SyncOffsetSeconds, -5, 5);
        lyrics.Providers = NormalizeProviders(lyrics.Providers);

        var system = System;
        system.ToggleHotkey = NormalizeOptionalText(system.ToggleHotkey);
        system.PauseHotkey = NormalizeOptionalText(system.PauseHotkey);
        system.SettingsHotkey = NormalizeOptionalText(system.SettingsHotkey);
    }

    private static string NormalizeText(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();

    // Empty hotkeys are valid: they disable the action instead of falling back
    // to the shipped defaults.
    private static string NormalizeOptionalText(string? value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();

    private static string NormalizeColor(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        var trimmed = value.Trim();
        return IsHexColor(trimmed) ? trimmed : fallback;
    }

    private static List<string> NormalizeColors(List<string>? values) =>
        values is null
            ? []
            : values
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(value => value.Trim())
                .Where(IsHexColor)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                // The editor caps the palette at 16 colours; truncate here too so
                // a hand-edited config file stays bounded.
                .Take(16)
                .ToList();

    private static List<string> NormalizeProviders(List<string>? values)
    {
        // A null list falls back to the shipped default; an explicit empty
        // list is preserved so the user can disable every provider.
        if (values is null)
        {
            return [.. LyricsProviderIds.DefaultIds];
        }

        return values
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Trim())
            .Where(id => LyricsProviderIds.Known.Contains(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<string> NormalizeTextList(List<string>? values) =>
        values is null
            ? []
            : values
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(value => value.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

    private static bool IsHexColor(string value) =>
        value.Length == 7 && value[0] == '#' && value.Skip(1).All(char.IsAsciiHexDigit);
}
