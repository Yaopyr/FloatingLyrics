using System.Windows;
using System.Windows.Media;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Materials;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;

namespace FloatingLyrics.App.Overlay;

public sealed record GlyphStyle(
    string FontFamily,
    double FontSize,
    FontWeight Weight,
    Color Color,
    Color OutlineColor,
    double OutlineThickness,
    double GlowStrength,
    double DpiScale,
    GlyphMaterial Material = GlyphMaterial.Standard,
    double MaterialStrength = AppearanceConfig.DefaultMaterialStrength)
{
    /// <summary>
    /// Resolved render mode from the material policy. Standard always bakes
    /// the baseline; Glass and MaterialFallback bake the material fill.
    /// </summary>
    public GlyphRenderMode RenderMode { get; init; } = GlyphRenderMode.Standard;

    /// <summary>
    /// Resolved material recipe for the active material; the zero recipe for
    /// Standard. Part of the record equality, so it is part of the cache key.
    /// </summary>
    public GlyphMaterialRecipe Recipe { get; init; } = GlyphMaterialRecipe.None;

    public Typeface CreateTypeface() =>
        new(new FontFamily(FontFamily), FontStyles.Normal, Weight, FontStretches.Normal);
}
