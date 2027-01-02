using System.Windows;
using System.Windows.Media;
using FloatingLyrics.App.Cover;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Cover;
using FloatingLyrics.Core.Materials;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace FloatingLyrics.App.Overlay;

public sealed record LineStyle(
    string FontFamily,
    double FontSize,
    FontWeight Weight,
    Color BaseColor,
    Color OutlineColor,
    double OutlineThickness,
    double GlowStrength,
    double Opacity,
    bool RandomColor,
    IReadOnlyList<Color> Palette,
    double JitterPixels,
    double JitterDegrees)
{
    /// <summary>Real DPI scale the glyphs must be baked at; 0 means "detect at render time".</summary>
    public double DpiScale { get; init; }

    /// <summary>Per-glyph size spread for <see cref="FontSizeVariationMode.PerCharacter"/>; 0 disables it.</summary>
    public double GlyphSizeVariation { get; init; }

    /// <summary>Stable seed for the per-glyph size pattern; set by the overlay prepare step.</summary>
    public int GlyphSizeSeed { get; init; }

    /// <summary>Glyph fill material applied when the glyph bitmap is baked.</summary>
    public GlyphMaterial Material { get; init; } = GlyphMaterial.Standard;

    /// <summary>Material strength 0–1; 0 equals Standard and is ignored there.</summary>
    public double MaterialStrength { get; init; } = AppearanceConfig.DefaultMaterialStrength;

    /// <summary>
    /// Resolved render mode from the material policy: Standard, real glass or
    /// the clean baked material fallback (ADR-0014).
    /// </summary>
    public GlyphRenderMode RenderMode { get; init; } = GlyphRenderMode.Standard;

    /// <summary>
    /// Resolved material recipe for the active material and strength; the
    /// zero recipe for Standard. In Glass and MaterialFallback modes the
    /// existing <see cref="BaseColor"/> / <see cref="Palette"/> /
    /// <see cref="RandomColor"/> fields carry the glass tint colours.
    /// </summary>
    public GlyphMaterialRecipe Recipe { get; init; } = GlyphMaterialRecipe.None;
}

public sealed record TranslationStyle(double Scale, double Opacity);

public sealed class LineStyleFactory
{
    private static readonly Color[] NeonPalette =
    [
        ParseColor("#4FE3FF", Colors.Cyan),
        ParseColor("#FF5CD6", Colors.Magenta),
        ParseColor("#B57CFF", Colors.MediumPurple),
        ParseColor("#66FFB2", Colors.MediumSpringGreen),
        ParseColor("#FFE45C", Colors.Gold),
    ];

    private static readonly Color[] CandyPalette =
    [
        ParseColor("#FF8FC7", Colors.HotPink),
        ParseColor("#FFC470", Colors.SandyBrown),
        ParseColor("#9BE564", Colors.YellowGreen),
        ParseColor("#6BD5FF", Colors.SkyBlue),
        ParseColor("#C49BFF", Colors.MediumPurple),
    ];

    private static readonly Color[] CoolPalette =
    [
        ParseColor("#6EC6FF", Colors.SkyBlue),
        ParseColor("#7FE7C4", Colors.MediumAquamarine),
        ParseColor("#9C9BFF", Colors.MediumSlateBlue),
        ParseColor("#B2F0FF", Colors.PaleTurquoise),
        ParseColor("#8AB4F8", Colors.CornflowerBlue),
    ];

    private static readonly Color[] WarmPalette =
    [
        ParseColor("#FFB067", Colors.SandyBrown),
        ParseColor("#FF7A7A", Colors.Salmon),
        ParseColor("#FFD166", Colors.Gold),
        ParseColor("#FF9E80", Colors.LightCoral),
        ParseColor("#FFC2A1", Colors.PeachPuff),
    ];

    /// <summary>
    /// Resolves the per-line style. <paramref name="coverPalette"/> is the
    /// current 封面调色板; it only takes effect while 封面取色 is on:
    /// single colour uses the palette primary as the base fill, random colour
    /// replaces the preset/custom palette with the five cover colours. When
    /// cover tinting is off or the palette is null the manual colour path runs
    /// unchanged. Outline colour is never touched by cover tinting; the
    /// resolved material fields (render mode, recipe) never touch cover
    /// tinting either.
    /// <paramref name="materialCapabilities"/> is the runtime capability set
    /// for real glass; null means "glass unavailable", which resolves any
    /// active material to the clean material fallback.
    /// </summary>
    public LineStyle Create(
        AppConfig config,
        int lineIndex,
        double dpiScale,
        Random random,
        CoverPalette? coverPalette = null,
        GlyphMaterialCapabilities? materialCapabilities = null)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(random);

        var appearance = config.Appearance;
        var animation = config.Animation;

        var fontSize = appearance.FontSize;
        var glyphSizeVariation = 0.0;
        switch (appearance.FontSizeVariationMode)
        {
            case FontSizeVariationMode.PerCharacter:
                glyphSizeVariation = Math.Clamp(appearance.FontSizeVariation, 0, 0.3);
                break;
            case FontSizeVariationMode.Off:
                // No variation: keep the configured size exactly.
                break;
            case FontSizeVariationMode.WholeLine:
            default:
                // WholeLine, and any unknown value Normalize could not repair,
                // keep the safe one-factor-per-line behavior.
                if (appearance.FontSizeVariation > 0)
                {
                    var factor = 1 + (random.NextDouble() * 2 - 1) * appearance.FontSizeVariation;
                    fontSize = Math.Clamp(fontSize * factor, 8, 200);
                }

                break;
        }

        var coverActive = appearance.CoverTint && coverPalette is not null;
        var palette = coverActive
            ? ResolveCoverPalette(coverPalette!.Value)
            : ResolvePalette(appearance);
        var randomColor = appearance.ColorMode == ColorMode.RandomColor && palette.Count > 0;
        var baseColor = randomColor
            ? palette[(lineIndex + random.Next(palette.Count)) % palette.Count]
            : coverActive
                ? coverPalette!.Value.Primary.ToWpfColor()
                : ParseColor(appearance.SingleColor, Colors.White);

        var resolution = GlyphMaterialPolicy.Resolve(
            appearance.Material,
            appearance.MaterialStrength,
            materialCapabilities);

        return new LineStyle(
            appearance.FontFamily,
            fontSize,
            ParseWeight(appearance.FontWeight),
            baseColor,
            ParseColor(appearance.OutlineColor, Colors.Black),
            appearance.OutlineEnabled ? Math.Max(0, appearance.OutlineThickness) : 0,
            Math.Clamp(appearance.GlowStrength, 0, 1),
            Math.Clamp(appearance.Opacity, 0, 1),
            randomColor,
            palette,
            Math.Max(0, animation.JitterPixels),
            Math.Max(0, animation.JitterDegrees))
        {
            DpiScale = dpiScale > 0 ? dpiScale : 1.0,
            GlyphSizeVariation = glyphSizeVariation,
            Material = resolution.Material,
            MaterialStrength = resolution.Strength,
            RenderMode = resolution.RenderMode,
            Recipe = resolution.Recipe,
        };
    }

    private static IReadOnlyList<Color> ResolveCoverPalette(CoverPalette coverPalette)
    {
        var colors = new Color[CoverPalette.ColorCount];
        for (var index = 0; index < colors.Length; index++)
        {
            colors[index] = coverPalette[index].ToWpfColor();
        }

        return colors;
    }

    private static IReadOnlyList<Color> ResolvePalette(AppearanceConfig appearance) => appearance.Palette switch
    {
        PalettePreset.Candy => CandyPalette,
        PalettePreset.Cool => CoolPalette,
        PalettePreset.Warm => WarmPalette,
        PalettePreset.Custom => ResolveCustomPalette(appearance.CustomPalette),
        _ => NeonPalette,
    };

    private static IReadOnlyList<Color> ResolveCustomPalette(List<string> customPalette)
    {
        var colors = new List<Color>(customPalette.Count);
        foreach (var value in customPalette)
        {
            colors.Add(ParseColor(value, Colors.White));
        }

        return colors.Count > 0 ? colors : NeonPalette;
    }

    private static FontWeight ParseWeight(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return FontWeights.SemiBold;
        }

        try
        {
            return (FontWeight)new FontWeightConverter().ConvertFromInvariantString(value)!;
        }
        catch (Exception ex) when (ex is FormatException or NotSupportedException)
        {
            return FontWeights.SemiBold;
        }
    }

    private static Color ParseColor(string? value, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        try
        {
            return (Color)ColorConverter.ConvertFromString(value)!;
        }
        catch (FormatException)
        {
            return fallback;
        }
    }
}
