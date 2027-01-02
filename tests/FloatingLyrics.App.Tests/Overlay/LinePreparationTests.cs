using System.Windows;
using System.Windows.Media.Media3D;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Cover;
using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Materials;
using FloatingLyrics.Core.Placement;
using Color = System.Windows.Media.Color;

namespace FloatingLyrics.App.Tests.Overlay;

/// <summary>
/// Locks down the line preparation math that the desktop overlay and the
/// settings stage must share. Glyph baking uses <c>RenderTargetBitmap</c>, so the
/// tests that call <see cref="LinePreparation.Plan"/> run on an STA thread.
/// </summary>
public class LinePreparationTests
{
    private static readonly PixelRect WorkArea = new(0, 0, 1920, 1080);

    private static readonly CoverPalette CoverPalette = new(
        new CoverColor(0xE8, 0x5D, 0x3A),
        new CoverColor(0x1F, 0xB8, 0xA6),
        new CoverColor(0xD9, 0x4F, 0xE0),
        new CoverColor(0x7A, 0xC9, 0x43),
        new CoverColor(0xE0, 0xC4, 0x3A));

    private static readonly CoverColor ManualSingleColor = new(0x12, 0x34, 0x56);

    [Fact]
    public void CreateAnimationSettings_MapsPerspectiveParallax()
    {
        var config = AppConfig.CreateDefault();
        config.Animation.Perspective3D = false;
        config.Animation.PerspectiveParallax = true;
        config.Animation.PerspectiveParallaxAmount = 0.75;
        config.Animation.PerspectiveYawMax = 42;

        var settings = LinePreparation.CreateAnimationSettings(config);

        Assert.False(settings.Perspective3D);
        Assert.True(settings.PerspectiveParallax);
        Assert.Equal(0.75, settings.PerspectiveParallaxAmount, 9);
        Assert.Equal(42, settings.PerspectiveYawMax);
    }

    [StaFact]
    public void Plan_WithOnlyPerspectiveParallax_UsesThe3DPipeline()    {
        var config = CreateConfig();
        config.Animation.PerspectiveParallax = true;
        var line = CreateLine("让歌词漂浮在屏幕之上");

        var plan = LinePreparation.Plan(
            line,
            0,
            config,
            1.0,
            WorkArea,
            new GlyphBitmapCache(),
            new TextMeasurer(),
            new Random(1234),
            motionAllowed: false);

        Assert.True(plan.Animation.PerspectiveParallax);
        Assert.Equal(2, plan.Plan.TextureScale);
        Assert.True(plan.Plan.PlaneMarginX > 0);
    }

    [StaFact]
    public void Plan_ProducesPositiveContentAndSurfaceInsidePadding()
    {
        var config = AppConfig.CreateDefault();
        var line = CreateLine("让歌词漂浮在屏幕之上");
        const double dpiScale = 1.0;

        var plan = LinePreparation.Plan(
            line,
            0,
            config,
            dpiScale,
            WorkArea,
            new GlyphBitmapCache(),
            new TextMeasurer(),
            new Random(1234),
            motionAllowed: false);

        Assert.True(plan.Plan.ContentSize.Width > 0);
        Assert.InRange(plan.StyleOpacity, 0, 1);

        var surface = LinePreparation.SurfaceSize(plan.Plan, dpiScale);
        Assert.True(surface.PixelWidth >= plan.Plan.ContentSize.Width);
        Assert.True(surface.PixelHeight >= plan.Plan.ContentSize.Height);

        var padding = LinePreparation.PaddingPixels(dpiScale);
        Assert.Equal(padding, surface.OffsetX);
        Assert.Equal(padding, surface.OffsetY);
    }

    [StaFact]
    public void Plan_IsDeterministicForTheSameSeed()
    {
        var config = AppConfig.CreateDefault();
        var line = CreateLine("让歌词漂浮在屏幕之上");
        var cache = new GlyphBitmapCache();
        var measurer = new TextMeasurer();

        var first = LinePreparation.Plan(
            line, 0, config, 1.0, WorkArea, cache, measurer, new Random(1234), motionAllowed: false);
        var second = LinePreparation.Plan(
            line, 0, config, 1.0, WorkArea, cache, measurer, new Random(1234), motionAllowed: false);

        Assert.Equal(first.Plan.ContentSize.Width, second.Plan.ContentSize.Width, 9);
        Assert.Equal(first.Plan.ContentSize.Height, second.Plan.ContentSize.Height, 9);
    }

    [StaFact]
    public void Plan_CarriesGlyphMaterialAndStrengthIntoTheStyle()
    {
        var config = CreateConfig();
        config.Appearance.Material = GlyphMaterial.Acrylic;
        config.Appearance.MaterialStrength = 0.8;
        var line = CreateLine("让歌词漂浮在屏幕之上");

        var plan = LinePreparation.Plan(
            line, 0, config, 1.0, WorkArea, new GlyphBitmapCache(), new TextMeasurer(), new Random(7), motionAllowed: false);

        Assert.Equal(GlyphMaterial.Acrylic, plan.Style.Material);
        Assert.Equal(0.8, plan.Style.MaterialStrength, 6);
    }

    [StaFact]
    public void Plan_CarriesResolvedMaterialResolutionIntoTheStyle()
    {
        var config = CreateConfig();
        config.Appearance.Material = GlyphMaterial.Acrylic;
        config.Appearance.MaterialStrength = 0.6;
        var line = CreateLine("让歌词漂浮在屏幕之上");

        var fallback = LinePreparation.Plan(
            line, 0, config, 1.0, WorkArea, new GlyphBitmapCache(), new TextMeasurer(), new Random(7), motionAllowed: false);

        Assert.Equal(GlyphRenderMode.MaterialFallback, fallback.Style.RenderMode);
        Assert.Equal(GlyphMaterial.Acrylic, fallback.Style.Material);
        Assert.Equal(0.6, fallback.Style.MaterialStrength, 6);
        Assert.Equal(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 0.6), fallback.Style.Recipe);

        var glass = LinePreparation.Plan(
            line, 0, config, 1.0, WorkArea, new GlyphBitmapCache(), new TextMeasurer(), new Random(7),
            motionAllowed: false, materialCapabilities: GlyphMaterialCapabilities.GlassReady);

        Assert.Equal(GlyphRenderMode.Glass, glass.Style.RenderMode);
        Assert.Equal(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 0.6), glass.Style.Recipe);
    }

    [StaFact]
    public void Plan_StandardOrZeroStrength_LeavesRenderModeStandardWithNoRecipe()
    {
        var line = CreateLine("让歌词漂浮在屏幕之上");

        var standardConfig = CreateConfig();
        standardConfig.Appearance.Material = GlyphMaterial.Standard;
        standardConfig.Appearance.MaterialStrength = 0.8;
        var standard = LinePreparation.Plan(
            line, 0, standardConfig, 1.0, WorkArea, new GlyphBitmapCache(), new TextMeasurer(), new Random(7),
            motionAllowed: false, materialCapabilities: GlyphMaterialCapabilities.GlassReady);

        Assert.Equal(GlyphRenderMode.Standard, standard.Style.RenderMode);
        Assert.Equal(GlyphMaterialRecipe.None, standard.Style.Recipe);

        var zeroConfig = CreateConfig();
        zeroConfig.Appearance.Material = GlyphMaterial.Frosted;
        zeroConfig.Appearance.MaterialStrength = 0;
        var zero = LinePreparation.Plan(
            line, 0, zeroConfig, 1.0, WorkArea, new GlyphBitmapCache(), new TextMeasurer(), new Random(7),
            motionAllowed: false, materialCapabilities: GlyphMaterialCapabilities.GlassReady);

        Assert.Equal(GlyphRenderMode.Standard, zero.Style.RenderMode);
        Assert.Equal(GlyphMaterialRecipe.None, zero.Style.Recipe);
    }

    [StaFact]
    public void Plan_GlassMode_CoverTint_KeepsCoverTintColoursOutlineAndRecipe()
    {
        var config = CreateConfig();
        config.Appearance.Material = GlyphMaterial.Acrylic;
        config.Appearance.MaterialStrength = 0.7;
        config.Appearance.CoverTint = true;
        config.Appearance.ColorMode = ColorMode.RandomColor;
        config.Appearance.Palette = PalettePreset.Neon;
        config.Appearance.OutlineColor = "#112233";
        config.Lyrics.ShowTranslation = true;
        var line = CreateLine("你好", "译文");

        // The fallback bake carries the cover tint in its translucent fill.
        var fallback = LinePreparation.Plan(
            line, 0, config, 1.0, WorkArea, new GlyphBitmapCache(), new TextMeasurer(), new Random(7),
            motionAllowed: false,
            coverPalette: CoverPalette);

        Assert.Equal(GlyphRenderMode.MaterialFallback, fallback.Style.RenderMode);
        Assert.Equal(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 0.7), fallback.Style.Recipe);
        Assert.True(fallback.Style.RandomColor);
        Assert.Equal(
            CoverPalette.Colors.Select(color => color.ToHex()),
            fallback.Style.Palette.Select(color => $"#{color.R:X2}{color.G:X2}{color.B:X2}"));
        Assert.Equal(Color.FromRgb(0x11, 0x22, 0x33), fallback.Style.OutlineColor);

        // The fill carries the cover tint (unit 0 gets the warm cover primary),
        // and stays translucent instead of the opaque standard fill.
        var pixels = fallback.Plan.Glyphs[0].Bitmap.Pixels;
        Assert.True(ContainsRedDominantPixel(pixels), "Expected the cover primary tint in the baked fill.");
        Assert.False(ContainsOpaqueColor(pixels, CoverPalette.Primary));

        Assert.NotNull(fallback.Plan.Translation);
        Assert.Contains(fallback.Plan.Translation!.Pixels, value => value != 0);
        Assert.True(fallback.Plan.Translation.Height > 0);

        // The glass layout uses the shell + mask layers; the shell keeps the
        // cover tint and outline colour while the mask stays colourless, and
        // the translation is baked through the same path.
        var glass = LinePreparation.Plan(
            line, 0, config, 1.0, WorkArea, new GlyphBitmapCache(), new TextMeasurer(), new Random(7),
            motionAllowed: false,
            coverPalette: CoverPalette,
            materialCapabilities: GlyphMaterialCapabilities.GlassReady);

        Assert.Equal(GlyphRenderMode.Glass, glass.Style.RenderMode);
        Assert.Equal(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 0.7), glass.Style.Recipe);
        Assert.True(glass.Plan.HasGlassLayers);
        Assert.All(glass.Plan.Glyphs, glyph => Assert.NotNull(glyph.Mask));
        Assert.NotNull(glass.Plan.TranslationMask);
        var shellPixels = glass.Plan.Glyphs[0].Bitmap.Pixels;
        Assert.True(ContainsRedDominantPixel(shellPixels), "Expected the cover primary tint in the glass shell.");
        Assert.False(ContainsOpaqueColor(shellPixels, CoverPalette.Primary), "The glass shell must not contain an opaque fill.");
        Assert.Contains(glass.Plan.Translation!.Pixels, value => value != 0);
        Assert.True(glass.Plan.Translation.Height > 0);
    }

    [StaFact]
    public void Plan_CoverTintSingleColor_BakesMainAndTranslationGlyphsWithTheCoverPrimary()
    {
        var config = CreateConfig();
        config.Appearance.CoverTint = true;
        config.Appearance.ColorMode = ColorMode.SingleColor;
        config.Appearance.SingleColor = ManualSingleColor.ToHex();
        config.Lyrics.ShowTranslation = true;
        var line = CreateLine("你好", "翻译");

        var plan = LinePreparation.Plan(
            line, 0, config, 1.0, WorkArea, new GlyphBitmapCache(), new TextMeasurer(), new Random(7),
            motionAllowed: false, coverPalette: CoverPalette);

        Assert.False(plan.Style.RandomColor);
        Assert.Equal(Color.FromRgb(0xE8, 0x5D, 0x3A), plan.Style.BaseColor);
        Assert.All(
            plan.Plan.Glyphs,
            glyph => Assert.True(
                ContainsOpaqueColor(glyph.Bitmap.Pixels, CoverPalette.Primary),
                $"Main glyph {glyph.UnitIndex} was not baked with the cover primary."));
        Assert.NotNull(plan.Plan.Translation);
        Assert.True(
            ContainsOpaqueColor(plan.Plan.Translation!.Pixels, CoverPalette.Primary),
            "The translation line must use the same cover primary as the main line.");
        Assert.False(ContainsOpaqueColor(plan.Plan.Glyphs[0].Bitmap.Pixels, ManualSingleColor));
    }

    [StaFact]
    public void Plan_CoverTintRandomColor_BakesEachUnitWithItsCoverPaletteColour()
    {
        var config = CreateConfig();
        config.Appearance.CoverTint = true;
        config.Appearance.ColorMode = ColorMode.RandomColor;
        config.Appearance.Palette = PalettePreset.Neon;
        var line = CreateLine("你好世界");

        var plan = LinePreparation.Plan(
            line, 0, config, 1.0, WorkArea, new GlyphBitmapCache(), new TextMeasurer(), new Random(7),
            motionAllowed: false, coverPalette: CoverPalette);

        Assert.True(plan.Style.RandomColor);
        Assert.Equal(CoverPalette.Colors.Select(color => color.ToHex()), plan.Style.Palette.Select(color => $"#{color.R:X2}{color.G:X2}{color.B:X2}"));
        Assert.Equal(4, plan.Plan.Glyphs.Count);
        foreach (var glyph in plan.Plan.Glyphs)
        {
            Assert.True(
                ContainsOpaqueColor(glyph.Bitmap.Pixels, CoverPalette[glyph.UnitIndex % CoverPalette.ColorCount]),
                $"Unit {glyph.UnitIndex} was not baked with its cover palette colour.");
        }
    }

    [StaFact]
    public void Plan_CoverTintOffOrMissingPalette_KeepsTheManualColourPathByteForByte()
    {
        var line = CreateLine("你好");
        var manualConfig = CreateConfig();
        manualConfig.Appearance.ColorMode = ColorMode.SingleColor;
        manualConfig.Appearance.SingleColor = ManualSingleColor.ToHex();

        var tintConfig = CreateConfig();
        tintConfig.Appearance.ColorMode = ColorMode.SingleColor;
        tintConfig.Appearance.SingleColor = ManualSingleColor.ToHex();
        tintConfig.Appearance.CoverTint = true;

        var manual = Plan(manualConfig, line);
        var manualWithPalette = Plan(manualConfig, line, CoverPalette);
        var tintWithNullPalette = Plan(tintConfig, line, coverPalette: null);

        foreach (var plan in new[] { manual, manualWithPalette, tintWithNullPalette })
        {
            Assert.False(plan.Style.RandomColor);
            Assert.Equal(Color.FromRgb(0x12, 0x34, 0x56), plan.Style.BaseColor);
            Assert.True(ContainsOpaqueColor(plan.Plan.Glyphs[0].Bitmap.Pixels, ManualSingleColor));
            Assert.False(ContainsOpaqueColor(plan.Plan.Glyphs[0].Bitmap.Pixels, CoverPalette.Primary));
        }

        // Manual colour path untouched: identical baked pixels in every fallback.
        Assert.Equal(manual.Plan.Glyphs[0].Bitmap.Pixels, manualWithPalette.Plan.Glyphs[0].Bitmap.Pixels);
        Assert.Equal(manual.Plan.Glyphs[0].Bitmap.Pixels, tintWithNullPalette.Plan.Glyphs[0].Bitmap.Pixels);

        static LinePlan Plan(AppConfig config, LyricLine line, CoverPalette? coverPalette = null) =>
            LinePreparation.Plan(
                line, 0, config, 1.0, WorkArea, new GlyphBitmapCache(), new TextMeasurer(), new Random(7),
                motionAllowed: false, coverPalette: coverPalette);
    }

    [StaTheory]
    [InlineData(GlyphMaterial.Acrylic)]
    [InlineData(GlyphMaterial.Frosted)]
    public void Plan_BakesMainAndTranslationGlyphsWithTheMaterial(GlyphMaterial material)
    {
        var line = CreateLine("你好", "翻译");
        var standardConfig = CreateConfig();
        standardConfig.Lyrics.ShowTranslation = true;
        var materialConfig = CreateConfig();
        materialConfig.Lyrics.ShowTranslation = true;
        materialConfig.Appearance.Material = material;
        materialConfig.Appearance.MaterialStrength = 0.8;

        var standard = LinePreparation.Plan(
            line, 0, standardConfig, 1.0, WorkArea, new GlyphBitmapCache(), new TextMeasurer(), new Random(7), motionAllowed: false);
        var baked = LinePreparation.Plan(
            line, 0, materialConfig, 1.0, WorkArea, new GlyphBitmapCache(), new TextMeasurer(), new Random(7), motionAllowed: false);

        Assert.NotNull(standard.Plan.Translation);
        Assert.NotNull(baked.Plan.Translation);
        Assert.Equal(GlyphRenderMode.Standard, standard.Style.RenderMode);
        Assert.Equal(GlyphRenderMode.MaterialFallback, baked.Style.RenderMode);
        Assert.NotEqual(standard.Plan.Translation!.Pixels, baked.Plan.Translation!.Pixels);
        Assert.NotEqual(standard.Plan.Glyphs[0].Bitmap.Pixels, baked.Plan.Glyphs[0].Bitmap.Pixels);
    }

    [StaFact]
    public void Plan_RespectsTheConfiguredWidthLimit()
    {
        const double dpiScale = 1.0;
        var limited = CreateConfig();
        limited.Layout.MaxWidthRatio = 0.2;

        var wide = CreateConfig();
        wide.Layout.MaxWidthRatio = 1.0;

        var line = CreateLine(new string('歌', 16));
        var cache = new GlyphBitmapCache();
        var measurer = new TextMeasurer();

        var limitedPlan = LinePreparation.Plan(
            line, 0, limited, dpiScale, WorkArea, cache, measurer, new Random(7), motionAllowed: false);
        var widePlan = LinePreparation.Plan(
            line, 0, wide, dpiScale, WorkArea, cache, measurer, new Random(7), motionAllowed: false);

        var padding = LinePreparation.PaddingPixels(dpiScale);
        var contentLimit = LineFit.ContentLimit(
            WorkArea.Width * limited.Layout.MaxWidthRatio,
            WorkArea.Width,
            padding);

        Assert.True(
            limitedPlan.Plan.ContentSize.Width <= contentLimit + 1e-6,
            $"Expected content width {limitedPlan.Plan.ContentSize.Width} to stay within {contentLimit}.");
        Assert.True(
            limitedPlan.Plan.ContentSize.Width < widePlan.Plan.ContentSize.Width,
            "Expected the smaller width budget to produce a narrower line.");
    }

    [StaFact]
    public void Plan_WithOnlyPerspectiveParallax_LongLineStaysInsideTheWidthLimitAndEnvelope()
    {
        const double dpiScale = 1.0;
        const double safety = 4;
        var config = CreateConfig();
        config.Animation.PerspectiveParallax = true;
        config.Animation.PerspectiveYawMax = 30;
        config.Animation.PerspectivePitchMax = 20;
        config.Animation.PerspectiveStrength = 0.6;
        config.Layout.MaxWidthRatio = 0.3;
        var line = CreateLine(new string('歌', 24));

        var plan = LinePreparation.Plan(
            line, 0, config, dpiScale, WorkArea, new GlyphBitmapCache(), new TextMeasurer(), new Random(7), motionAllowed: false);

        Assert.True(plan.Plan.PerspectiveEnabled);
        Assert.Equal(24, plan.Plan.Glyphs.Count);

        // The width fit measures the envelope content, so even the worst-case
        // mouse tilt stays inside the configured width budget.
        var contentLimit = LineFit.ContentLimit(
            WorkArea.Width * config.Layout.MaxWidthRatio,
            WorkArea.Width,
            LinePreparation.PaddingPixels(dpiScale));
        Assert.True(
            plan.Plan.ContentSize.Width * dpiScale <= contentLimit + 1e-6,
            $"Expected content width {plan.Plan.ContentSize.Width * dpiScale} to stay within {contentLimit}.");

        double[] directions = [-1, -0.5, 0, 0.5, 1];
        foreach (var horizontal in directions)
        {
            foreach (var vertical in directions)
            {
                var pose = PerspectiveLayout.Compose(
                    plan.Plan.BasePose,
                    config.Animation.PerspectiveYawMax,
                    config.Animation.PerspectivePitchMax,
                    horizontal,
                    vertical,
                    1);
                var matrix = PerspectiveProjection.BuildPlaneToWindow(plan.Plan, pose);
                var content = new Rect(
                    plan.Plan.PlaneMarginX,
                    plan.Plan.PlaneMarginY,
                    plan.Plan.LayoutWidth,
                    plan.Plan.LayoutHeight);
                Point[] corners = [content.TopLeft, content.TopRight, content.BottomRight, content.BottomLeft];
                foreach (var corner in corners)
                {
                    var projected = matrix.Transform(new Point4D(corner.X, corner.Y, 0, 1));
                    Assert.True(projected.W > 0);
                    var x = projected.X / projected.W;
                    var y = projected.Y / projected.W;
                    Assert.InRange(x, safety - 1e-6, plan.Plan.ContentSize.Width - safety + 1e-6);
                    Assert.InRange(y, safety - 1e-6, plan.Plan.ContentSize.Height - safety + 1e-6);
                }
            }
        }
    }

    [StaFact]
    public void Plan_WithBothPerspectiveSwitches_LongLineStaysInsideTheWidthLimitAndEnvelope()
    {
        const double dpiScale = 1.0;
        const double safety = 4;
        var config = CreateConfig();
        config.Animation.Perspective3D = true;
        config.Animation.PerspectiveParallax = true;
        config.Layout.MaxWidthRatio = 0.3;
        var line = CreateLine(new string('歌', 24));

        var plan = LinePreparation.Plan(
            line, 0, config, dpiScale, WorkArea, new GlyphBitmapCache(), new TextMeasurer(), new Random(7), motionAllowed: false);

        // The whole line stays rendered (all 24 glyphs, possibly slightly
        // shrunk by the fit) and the dual-switch envelope fits the width budget.
        Assert.True(plan.Plan.PerspectiveEnabled);
        Assert.Equal(24, plan.Plan.Glyphs.Count);
        Assert.True(Math.Abs(plan.Plan.BasePose.YawDegrees) > 0);
        Assert.True(plan.Plan.BasePose.PitchDegrees < 0);
        Assert.InRange(plan.Style.FontSize, config.Appearance.FontSize * LinePreparation.MinFontScale - 1e-6, config.Appearance.FontSize + 1e-6);

        var contentLimit = LineFit.ContentLimit(
            WorkArea.Width * config.Layout.MaxWidthRatio,
            WorkArea.Width,
            LinePreparation.PaddingPixels(dpiScale));
        Assert.True(
            plan.Plan.ContentSize.Width * dpiScale <= contentLimit + 1e-6,
            $"Expected content width {plan.Plan.ContentSize.Width * dpiScale} to stay within {contentLimit}.");

        // Every allowed mouse pose keeps all four content corners in front of
        // the eye and inside the reserved content box.
        double[] directions = [-1, -0.5, 0, 0.5, 1];
        foreach (var horizontal in directions)
        {
            foreach (var vertical in directions)
            {
                var pose = PerspectiveLayout.Compose(
                    plan.Plan.BasePose,
                    config.Animation.PerspectiveYawMax,
                    config.Animation.PerspectivePitchMax,
                    horizontal,
                    vertical,
                    1);
                Assert.Equal(plan.Plan.BasePose.RollDegrees, pose.RollDegrees, 9);
                Assert.Equal(plan.Plan.BasePose.PerspectiveStrength, pose.PerspectiveStrength, 9);

                var matrix = PerspectiveProjection.BuildPlaneToWindow(plan.Plan, pose);
                var content = new Rect(
                    plan.Plan.PlaneMarginX,
                    plan.Plan.PlaneMarginY,
                    plan.Plan.LayoutWidth,
                    plan.Plan.LayoutHeight);
                Point[] corners = [content.TopLeft, content.TopRight, content.BottomRight, content.BottomLeft];
                foreach (var corner in corners)
                {
                    var projected = matrix.Transform(new Point4D(corner.X, corner.Y, 0, 1));
                    Assert.True(projected.W > 0);
                    var x = projected.X / projected.W;
                    var y = projected.Y / projected.W;
                    Assert.InRange(x, safety - 1e-6, plan.Plan.ContentSize.Width - safety + 1e-6);
                    Assert.InRange(y, safety - 1e-6, plan.Plan.ContentSize.Height - safety + 1e-6);
                }
            }
        }
    }

    [StaFact]
    public void Plan_DualPerspective_ConsumesNoExtraRandomDrawsComparedToRandomOnly()
    {
        var randomOnlyConfig = CreateConfig();
        randomOnlyConfig.Animation.Perspective3D = true;
        var dualConfig = CreateConfig();
        dualConfig.Animation.Perspective3D = true;
        dualConfig.Animation.PerspectiveParallax = true;
        var line = CreateLine("你好世界");
        var cache = new GlyphBitmapCache();
        var measurer = new TextMeasurer();
        var randomOnly = new Random(1234);
        var dual = new Random(1234);

        var randomOnlyPlan = LinePreparation.Plan(
            line, 0, randomOnlyConfig, 1.0, WorkArea, cache, measurer, randomOnly, motionAllowed: false);
        var dualPlan = LinePreparation.Plan(
            line, 0, dualConfig, 1.0, WorkArea, cache, measurer, dual, motionAllowed: false);

        Assert.False(randomOnlyPlan.Animation.PerspectiveParallax);
        Assert.True(dualPlan.Animation.PerspectiveParallax);

        // The random base pose matches and the seeded stream is left at the
        // same position, so FL_DETERMINISTIC_SEED stays reproducible.
        Assert.Equal(randomOnlyPlan.Plan.BasePose, dualPlan.Plan.BasePose);
        Assert.Equal(randomOnly.Next(), dual.Next());
    }

    [Fact]
    public void PreviewLineFactory_SplitsTextIntoUnitsAndKeepsTranslation()
    {
        const string text = "让歌词漂浮在屏幕之上";

        var line = PreviewLineFactory.Create(text, "翻译");

        Assert.InRange(line.Units.Count, 3, 5);
        Assert.Equal(text, string.Concat(line.Units.Select(unit => unit.Text)));
        Assert.Equal(text, line.Text);
        Assert.Equal("翻译", line.Translation);

        // Each unit's End chains to the next unit's AppearAt; the last unit runs
        // to the synthesized line End so the pop duration has a real window.
        for (var i = 0; i < line.Units.Count; i++)
        {
            var expectedEnd = i + 1 < line.Units.Count
                ? line.Units[i + 1].AppearAt
                : line.End;
            Assert.Equal(expectedEnd, line.Units[i].End);
        }
    }

    [StaFact]
    public void Place_KeepsTheLineInsideTheWorkArea()
    {
        var config = CreateConfig();
        var line = CreateLine("让歌词漂浮在屏幕之上");
        var plan = LinePreparation.Plan(
            line, 0, config, 1.0, WorkArea,
            new GlyphBitmapCache(), new TextMeasurer(), new Random(99), motionAllowed: false);

        var rect = LinePlacement.Place(
            plan.Plan,
            1.0,
            config,
            WorkArea,
            Array.Empty<PixelRect>(),
            new Random(99));

        Assert.True(rect.X >= WorkArea.X - 1e-6);
        Assert.True(rect.Y >= WorkArea.Y - 1e-6);
        Assert.True(rect.Right <= WorkArea.Right + 1e-6);
        Assert.True(rect.Bottom <= WorkArea.Bottom + 1e-6);
    }

    private static AppConfig CreateConfig()
    {
        var config = AppConfig.CreateDefault();

        // A flat, motionless layout keeps the content size a direct function of
        // the wrap width so the width-limit assertion is not blurred by the 3D
        // projection or the ambient motion margins.
        config.Appearance.FontFamily = "Segoe UI";
        config.Animation.Perspective3D = false;
        return config;
    }

    private static LyricLine CreateLine(string text, string? translation = null) => new(
        TimeSpan.Zero,
        TimeSpan.FromSeconds(5),
        text,
        translation,
        text.Select(character => new LyricUnit(character.ToString(), TimeSpan.Zero, false)).ToArray());

    /// <summary>
    /// True when the premultiplied BGRA pixels contain a fully opaque pixel of
    /// exactly <paramref name="color"/> (the glyph fill of a Standard bake).
    /// </summary>
    private static bool ContainsOpaqueColor(byte[] pixels, CoverColor color)
    {
        for (var index = 0; index + 3 < pixels.Length; index += 4)
        {
            if (pixels[index + 3] == 255
                && pixels[index] == color.Blue
                && pixels[index + 1] == color.Green
                && pixels[index + 2] == color.Red)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// True when any premultiplied pixel is visibility-bearing and red-dominant,
    /// which the warm cover primary keeps even after the fallback haze lifts it
    /// toward white and the grain perturbs it slightly.
    /// </summary>
    private static bool ContainsRedDominantPixel(byte[] pixels)
    {
        for (var index = 0; index + 3 < pixels.Length; index += 4)
        {
            if (pixels[index + 3] >= 24
                && pixels[index + 2] > pixels[index + 1]
                && pixels[index + 2] > pixels[index])
            {
                return true;
            }
        }

        return false;
    }
}
