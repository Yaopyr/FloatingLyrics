using System.Windows;
using System.Windows.Media;
using FloatingLyrics.Core.Config;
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
    public Typeface CreateTypeface() =>
        new(new FontFamily(FontFamily), FontStyles.Normal, Weight, FontStretches.Normal);
}
