using System.Collections;
using System.Reflection;
using FloatingLyrics.App.Settings;
using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// Reset scopes from design doc section 14. Each scope restores only the fields
/// its UI section actually shows; every other field has to survive untouched,
/// which is why the assertions walk every property of every config section
/// instead of a hand-picked subset.
/// </summary>
public class SettingsScopesTests
{
    private static readonly string[] SectionNames = ["Appearance", "Animation", "Layout", "Lyrics", "System"];

    /// <summary>Field whitelist per scope, transcribed from design doc section 14.</summary>
    private static readonly Dictionary<SettingsScope, string[]> Whitelist = new()
    {
        [SettingsScope.Appearance] =
        [
            "Appearance.FontFamily",
            "Appearance.FontSize",
            "Appearance.FontWeight",
            "Appearance.Opacity",
            "Appearance.ColorMode",
            "Appearance.Palette",
            "Appearance.SingleColor",
            "Appearance.CustomPalette",
            "Appearance.OutlineEnabled",
            "Appearance.OutlineColor",
            "Appearance.OutlineThickness",
            "Appearance.GlowStrength",
            "Appearance.Material",
            "Appearance.MaterialStrength",
            "Appearance.CoverTint",
            "Appearance.FontSizeVariation",
            "Appearance.FontSizeVariationMode",
            "Lyrics.ShowTranslation",
        ],
        [SettingsScope.Animation] =
        [
            "Animation.Elastic",
            "Animation.Rotate",
            "Animation.FlyIn",
            "Animation.SpeedMultiplier",
            "Animation.JitterPixels",
            "Animation.JitterDegrees",
            "Animation.FadeOutMs",
            "Animation.Perspective3D",
            "Animation.PerspectiveParallax",
            "Animation.PerspectiveParallaxAmount",
            "Animation.PerspectiveYawMax",
            "Animation.PerspectivePitchMax",
            "Animation.PerspectiveRollMax",
            "Animation.PerspectiveStrength",
            "Animation.FloatAmplitude",
            "Animation.FloatSpeed",
            "Animation.ShakeAmplitude",
            "Animation.MotionMode",
            "Animation.ExitEffect",
            "Animation.ExitEffects",
            "Animation.MusicReactiveEnabled",
            "Animation.MusicReactiveIntensity",
            "Animation.GlitchBurstEffects",
            "Animation.GlitchPersistentEffects",
            "Animation.GlitchBurst",
            "Animation.GlitchPersistent",
            "Animation.GlitchIntensity",
            "Animation.GlitchIntervalSeconds",
        ],
        [SettingsScope.Layout] =
        [
            "Layout.MaxVisibleLines",
            "Layout.Margin",
            "Layout.Gap",
            "Layout.MaxWidthRatio",
            "Layout.AvoidOverlap",
            "Layout.Monitors",
        ],
        [SettingsScope.System] =
        [
            "System.AutoStart",
            "System.ToggleHotkey",
            "System.PauseHotkey",
            "System.SettingsHotkey",
            "System.ShowTaskbarWidget",
            "System.FollowAnyPlayer",
            "System.NeteaseMemoryClock",
        ],
        [SettingsScope.Lyrics] = ["Lyrics.SyncOffsetSeconds"],
    };

    [Fact]
    public void ResetAppearance_RestoresTheWhitelistAndKeepsEveryOtherField() =>
        AssertScopeResetsOnlyItsWhitelist(SettingsScope.Appearance);

    [Fact]
    public void ResetAnimation_RestoresTheWhitelistAndKeepsEveryOtherField() =>
        AssertScopeResetsOnlyItsWhitelist(SettingsScope.Animation);

    [Fact]
    public void ResetLayout_RestoresTheWhitelistAndKeepsEveryOtherField() =>
        AssertScopeResetsOnlyItsWhitelist(SettingsScope.Layout);

    [Fact]
    public void ResetSystem_RestoresTheWhitelistAndKeepsEveryOtherField() =>
        AssertScopeResetsOnlyItsWhitelist(SettingsScope.System);

    [Fact]
    public void ResetLyrics_RestoresTheWhitelistAndKeepsEveryOtherField() =>
        AssertScopeResetsOnlyItsWhitelist(SettingsScope.Lyrics);

    private static void AssertScopeResetsOnlyItsWhitelist(SettingsScope scope)
    {
        var config = CreateFullyCustomized();
        var untouched = CreateFullyCustomized();
        var defaults = AppConfig.CreateDefault();

        SettingsScopes.Reset(scope, config);

        var whitelist = Whitelist[scope];
        var problems = new List<string>();
        foreach (var (section, property) in AllFields())
        {
            var key = $"{section}.{property}";
            var expected = whitelist.Contains(key)
                ? Read(defaults, section, property)
                : Read(untouched, section, property);
            var actual = Read(config, section, property);
            if (!ValuesEqual(expected, actual))
            {
                problems.Add($"{key}: expected {Describe(expected)} but was {Describe(actual)}.");
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void ResetAppearance_RestoresGlowStrengthToDefaultHalf()
    {
        var config = CreateFullyCustomized();
        config.Appearance.GlowStrength = 0.1;

        SettingsScopes.Reset(SettingsScope.Appearance, config);

        Assert.Equal(0.5, config.Appearance.GlowStrength);
    }

    [Theory]
    [InlineData(GlyphMaterial.Acrylic)]
    [InlineData(GlyphMaterial.Frosted)]
    public void ResetAppearance_RestoresStandardMaterialAtHalfStrength(GlyphMaterial material)
    {
        var config = CreateFullyCustomized();
        config.Appearance.Material = material;
        config.Appearance.MaterialStrength = 0.9;

        SettingsScopes.Reset(SettingsScope.Appearance, config);

        Assert.Equal(GlyphMaterial.Standard, config.Appearance.Material);
        Assert.Equal(0.5, config.Appearance.MaterialStrength);
    }

    [Fact]
    public void ResetAppearance_RestoresCoverTintOff()
    {
        var config = CreateFullyCustomized();
        config.Appearance.CoverTint = true;

        SettingsScopes.Reset(SettingsScope.Appearance, config);

        Assert.False(config.Appearance.CoverTint);
    }

    [Fact]
    public void System_RestoresAutoStartAndHotkeysOnly()
    {
        var config = CreateFullyCustomized();

        SettingsScopes.Reset(SettingsScope.System, config);

        var defaults = new SystemConfig();
        Assert.Equal(defaults.AutoStart, config.System.AutoStart);
        Assert.Equal(defaults.ToggleHotkey, config.System.ToggleHotkey);
        Assert.Equal(defaults.PauseHotkey, config.System.PauseHotkey);
        Assert.Equal(defaults.SettingsHotkey, config.System.SettingsHotkey);
        Assert.Equal(defaults.ShowTaskbarWidget, config.System.ShowTaskbarWidget);
        Assert.Equal(defaults.FollowAnyPlayer, config.System.FollowAnyPlayer);

        Assert.Equal(4, config.Layout.MaxVisibleLines);
        Assert.Equal(40, config.Appearance.FontSize);
        Assert.Equal(2.5, config.Lyrics.SyncOffsetSeconds);
    }

    [Fact]
    public void Lyrics_RestoresSyncOffsetOnly()
    {
        var config = CreateFullyCustomized();

        SettingsScopes.Reset(SettingsScope.Lyrics, config);

        Assert.Equal(0, config.Lyrics.SyncOffsetSeconds);
        Assert.True(config.Lyrics.ShowTranslation);
    }

    [Fact]
    public void ResetAll_RestoresTheWholeConfiguration()
    {
        var config = CreateFullyCustomized();

        SettingsScopes.ResetAll(config);

        Assert.Equal(ConfigStore.Serialize(AppConfig.CreateDefault()), ConfigStore.Serialize(config));
    }

    /// <summary>
    /// Guards the fixture itself: if a new config field is added and the fixture
    /// stops covering it, the per-scope "other fields stay untouched" assertions
    /// would silently stop testing that field.
    /// </summary>
    [Fact]
    public void CustomizedConfig_ChangesEveryField()
    {
        var customized = CreateFullyCustomized();
        var defaults = AppConfig.CreateDefault();

        var atDefault = AllFields()
            .Where(field => ValuesEqual(
                Read(customized, field.Section, field.Property),
                Read(defaults, field.Section, field.Property)))
            .Select(field => $"{field.Section}.{field.Property}")
            .ToList();

        Assert.True(
            atDefault.Count == 0,
            $"CreateFullyCustomized left these fields at their defaults: {string.Join(", ", atDefault)}.");
    }

    /// <summary>
    /// Design doc section 14 restores whole sections for 外观 / 动效 / 布局. A field
    /// added to one of those sections has to reach both the implementation and this
    /// whitelist, otherwise the per-scope assertions would keep it as "not owned by
    /// the scope" and pass while the section is only partly restored.
    /// </summary>
    [Fact]
    public void Whitelist_CoversEveryFieldOfTheWholeSectionScopes()
    {
        var missing = new List<string>();
        foreach (var (section, property) in AllFields())
        {
            var key = $"{section}.{property}";
            var required = section switch
            {
                "Appearance" => true,
                "Animation" => true,
                "Layout" => true,
                _ => false,
            };

            if (!required)
            {
                continue;
            }

            var scope = section switch
            {
                "Appearance" => SettingsScope.Appearance,
                "Animation" => SettingsScope.Animation,
                _ => SettingsScope.Layout,
            };

            if (!Whitelist[scope].Contains(key))
            {
                missing.Add(key);
            }
        }

        Assert.True(
            missing.Count == 0,
            $"These whole-section fields are missing from the reset whitelist: {string.Join(", ", missing)}.");
    }

    [Fact]
    public void Reset_RejectsAnUnknownScope()
    {
        var config = AppConfig.CreateDefault();

        Assert.Throws<ArgumentOutOfRangeException>(() => SettingsScopes.Reset((SettingsScope)999, config));
    }

    private static AppConfig CreateFullyCustomized() => new()
    {
        Appearance = new AppearanceConfig
        {
            FontFamily = "Arial",
            FontSize = 40,
            FontWeight = "Bold",
            Opacity = 0.5,
            ColorMode = ColorMode.RandomColor,
            Palette = PalettePreset.Warm,
            SingleColor = "#123456",
            CustomPalette = ["#ABCDEF", "#0F0F0F"],
            OutlineEnabled = false,
            OutlineColor = "#654321",
            OutlineThickness = 3,
            GlowStrength = 0.1,
            Material = GlyphMaterial.Acrylic,
            MaterialStrength = 0.8,
            CoverTint = true,
            FontSizeVariation = 0.1,
            FontSizeVariationMode = FontSizeVariationMode.PerCharacter,
        },
        Animation = new AnimationConfig
        {
            Elastic = false,
            Rotate = false,
            FlyIn = false,
            SpeedMultiplier = 1.5,
            JitterPixels = 6,
            JitterDegrees = 8,
            FadeOutMs = 900,
            Perspective3D = false,
            PerspectiveParallax = true,
            PerspectiveParallaxAmount = 0.8,
            PerspectiveYawMax = 45,
            PerspectivePitchMax = 30,
            PerspectiveRollMax = 10,
            PerspectiveStrength = 0.5,
            FloatAmplitude = 9,
            FloatSpeed = 2,
            ShakeAmplitude = 4,
            MotionMode = MotionMode.WholeLine,
            ExitEffect = ExitEffect.Fade,
            ExitEffects = [ExitEffect.Fade, ExitEffect.Dust],
            MusicReactiveEnabled = true,
            MusicReactiveIntensity = 0.25,
            GlitchBurstEffects = [GlitchBurstEffect.Slice],
            GlitchPersistentEffects = [GlitchPersistentEffect.Scanline],
            GlitchBurst = true,
            GlitchPersistent = true,
            GlitchIntensity = 0.75,
            GlitchIntervalSeconds = 11,
        },
        Layout = new LayoutConfig
        {
            MaxVisibleLines = 4,
            Margin = 20,
            Gap = 10,
            MaxWidthRatio = 0.8,
            AvoidOverlap = false,
            Monitors = ["DISPLAY2"],
        },
        Lyrics = new LyricConfig
        {
            ShowTranslation = true,
            SyncOffsetSeconds = 2.5,
            Providers = ["qq"],
        },
        System = new SystemConfig
        {
            FollowAnyPlayer = true,
            AutoStart = true,
            ShowTaskbarWidget = false,
            NeteaseMemoryClock = false,
            ToggleHotkey = "Ctrl+Alt+1",
            PauseHotkey = "Ctrl+Alt+2",
            SettingsHotkey = "Ctrl+Alt+3",
        },
    };

    private static IEnumerable<(string Section, string Property)> AllFields()
    {
        foreach (var section in SectionNames)
        {
            var sectionType = typeof(AppConfig).GetProperty(section)!.PropertyType;
            foreach (var property in sectionType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                yield return (section, property.Name);
            }
        }
    }

    private static object? Read(AppConfig config, string section, string property)
    {
        var sectionValue = typeof(AppConfig).GetProperty(section)!.GetValue(config);
        return sectionValue!.GetType().GetProperty(property)!.GetValue(sectionValue);
    }

    private static bool ValuesEqual(object? expected, object? actual) =>
        expected is IEnumerable expectedItems && actual is IEnumerable actualItems && expected is not string
            ? expectedItems.Cast<object?>().SequenceEqual(actualItems.Cast<object?>())
            : Equals(expected, actual);

    private static string Describe(object? value) => value switch
    {
        null => "null",
        string text => $"\"{text}\"",
        IEnumerable items => $"[{string.Join(", ", items.Cast<object?>())}]",
        _ => value.ToString() ?? "null",
    };
}
