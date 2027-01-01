using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Placement;

namespace FloatingLyrics.App.Tests.Overlay;

/// <summary>
/// Locks down the line preparation math that the desktop overlay and the
/// settings stage must share. Glyph baking uses <c>RenderTargetBitmap</c>, so the
/// tests that call <see cref="LinePreparation.Plan"/> run on an STA thread.
/// </summary>
public class LinePreparationTests
{
    private static readonly PixelRect WorkArea = new(0, 0, 1920, 1080);

    [Fact]
    public void CreateAnimationSettings_MapsPerspectiveParallax()
    {
        var config = AppConfig.CreateDefault();
        config.Animation.Perspective3D = false;
        config.Animation.PerspectiveParallax = true;
        config.Animation.PerspectiveYawMax = 42;

        var settings = LinePreparation.CreateAnimationSettings(config);

        Assert.False(settings.Perspective3D);
        Assert.True(settings.PerspectiveParallax);
        Assert.Equal(42, settings.PerspectiveYawMax);
    }

    [StaFact]
    public void Plan_WithOnlyPerspectiveParallax_UsesThe3DPipeline()
    {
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

    private static LyricLine CreateLine(string text) => new(
        TimeSpan.Zero,
        TimeSpan.FromSeconds(5),
        text,
        null,
        text.Select(character => new LyricUnit(character.ToString(), TimeSpan.Zero, false)).ToArray());
}
