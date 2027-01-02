using FloatingLyrics.App.Overlay;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Cover;
using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Materials;
using FloatingLyrics.Core.Placement;

namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// Shared preparation math for one lyric line. The desktop overlay and the
/// settings stage both call it, so a line laid out for the stage is identical to
/// the one the overlay would render. It owns the numeric constants and the
/// plan/surface-size math only; surface creation and the compositor/timeline
/// construction stay with the caller.
/// </summary>
internal static class LinePreparation
{
    /// <summary>Transparent border around the visible lyric, in DIP.</summary>
    internal const double WindowPadding = 120;

    /// <summary>Lower bound of the width-fit font scale.</summary>
    internal const double MinFontScale = 0.5;

    /// <summary>Maximum number of wrapped rows before the font starts shrinking.</summary>
    internal const int MaxWrappedRows = 2;

    /// <summary>Translation font size relative to the lyric font size.</summary>
    internal const double TranslationScale = 0.55;

    /// <summary>Translation opacity multiplier.</summary>
    internal const double TranslationOpacity = 0.85;

    /// <summary>Delay between the synthetic preview units, in milliseconds.</summary>
    internal const int PreviewUnitIntervalMs = 120;

    // Stateless; one shared instance keeps the call shape identical to the
    // former overlay field without touching any state.
    private static readonly LineStyleFactory StyleFactory = new();

    /// <summary>
    /// Resolves the config into the immutable animation settings that both the
    /// layout and the timeline consume.
    /// </summary>
    internal static AnimationSettings CreateAnimationSettings(AppConfig config)
    {
        var animation = config.Animation;
        return new AnimationSettings(
            animation.Elastic,
            animation.Rotate,
            animation.FlyIn,
            animation.SpeedMultiplier,
            animation.JitterPixels,
            animation.JitterDegrees,
            animation.FadeOutMs,
            animation.Perspective3D,
            animation.PerspectiveYawMax,
            animation.PerspectivePitchMax,
            animation.PerspectiveRollMax,
            animation.PerspectiveStrength,
            animation.FloatAmplitude,
            animation.FloatSpeed,
            animation.ShakeAmplitude,
            animation.MotionMode,
            animation.ExitEffect,
            animation.GlitchBurstEffects,
            animation.GlitchPersistentEffects,
            animation.GlitchIntensity,
            animation.GlitchIntervalSeconds,
            animation.PerspectiveParallax,
            animation.PerspectiveParallaxAmount);
    }

    /// <summary>
    /// Measures and lays out one line: style, wrap width, the two width-fit
    /// rebuilds and the final style opacity. Consumes <paramref name="random"/>
    /// in the same order the overlay always has, so a seeded run stays
    /// reproducible.
    /// </summary>
    /// <param name="dpiScale">Positive DIP-to-pixel scale of the target monitor.</param>
    /// <param name="workArea">Target monitor work area in physical pixels.</param>
    /// <param name="motionAllowed">
    /// Whether ambient float/shake can run; callers pass
    /// <c>SystemParameters.ClientAreaAnimation</c>.
    /// </param>
    /// <param name="coverPalette">
    /// Optional current 封面调色板; only used while 封面取色 is on, otherwise
    /// the manual colour path runs unchanged.
    /// </param>
    /// <param name="materialCapabilities">
    /// Optional runtime capabilities for real host-backdrop glass, resolved by
    /// <see cref="MaterialCapabilityService"/>; null means "glass unavailable"
    /// so any active material resolves to the clean material fallback.
    /// </param>
    internal static LinePlan Plan(
        LyricLine line,
        int lineIndex,
        AppConfig config,
        double dpiScale,
        PixelRect workArea,
        GlyphBitmapCache cache,
        TextMeasurer measurer,
        Random random,
        bool motionAllowed,
        CoverPalette? coverPalette = null,
        GlyphMaterialCapabilities? materialCapabilities = null)
    {
        // The configured maximum applies to the visible lyric, not to the
        // transparent window padding that exists for exit motion. It is also
        // the wrap width: long lines grow into rows instead of shrinking every
        // glyph below a readable size.
        var maxWidth = workArea.Width * config.Layout.MaxWidthRatio;
        var paddingPixels = (int)Math.Round(WindowPadding * dpiScale);
        var contentLimit = LineFit.ContentLimit(maxWidth, workArea.Width, paddingPixels);
        var maxContentWidthDip = contentLimit / dpiScale;

        var animation = CreateAnimationSettings(config);
        var translation = config.Lyrics.ShowTranslation && !string.IsNullOrWhiteSpace(line.Translation)
            ? new TranslationStyle(TranslationScale, TranslationOpacity)
            : null;

        var style = StyleFactory.Create(config, lineIndex, dpiScale, random, coverPalette, materialCapabilities);

        // The per-unit size pattern is keyed on the line, so relayouts (style
        // refresh, width fit) keep the same glyph sizes for the same line.
        style = style with { GlyphSizeSeed = GlyphSizeRandom.SeedForLine(lineIndex, line.Start.Ticks) };
        var plan = LineLayoutBuilder.Build(
            line,
            style,
            cache,
            animation,
            translation,
            measurer,
            random,
            motionAllowed,
            maxContentWidthDip,
            MaxWrappedRows);

        // Wrapping usually removes the overflow; this second pass only shrinks
        // the residual introduced by 3D projection, rounding or a single unit
        // that is wider than the row.
        var originalFontSize = style.FontSize;
        var contentWidth = plan.ContentSize.Width * dpiScale;
        var ratio = LineFit.FitScale(contentWidth, contentLimit, MinFontScale);
        if (ratio < 1.0)
        {
            style = style with { FontSize = originalFontSize * ratio };
            plan = LineLayoutBuilder.Build(
                line,
                style,
                cache,
                animation,
                translation,
                measurer,
                random,
                motionAllowed,
                maxContentWidthDip,
                MaxWrappedRows);

            // Glyph spacing does not scale perfectly linearly, so a very long
            // line can still overflow after the proportional rebuild. Follow
            // the residual error with one more rebuild instead of jumping to
            // the minimum scale, which made ordinary long lines unreadably
            // small. There is still no layout loop.
            var rebuiltWidth = plan.ContentSize.Width * dpiScale;
            if (rebuiltWidth > contentLimit)
            {
                var refinedFontSize = LineFit.RefineFontSize(
                    style.FontSize,
                    originalFontSize,
                    rebuiltWidth,
                    contentLimit,
                    MinFontScale);
                if (refinedFontSize < style.FontSize - 0.01)
                {
                    style = style with { FontSize = refinedFontSize };
                    plan = LineLayoutBuilder.Build(
                        line,
                        style,
                        cache,
                        animation,
                        translation,
                        measurer,
                        random,
                        motionAllowed,
                        maxContentWidthDip,
                        MaxWrappedRows);
                }
            }
        }

        return new LinePlan(
            style,
            plan,
            animation,
            translation,
            Math.Clamp(style.Opacity, 0, 1));
    }

    /// <summary>
    /// Device-pixel size of the layered surface plus the content offset that
    /// keeps the visible lyric centered inside the transparent padding.
    /// </summary>
    internal static LineSurfaceSize SurfaceSize(LineLayoutPlan plan, double dpiScale)
    {
        var pixelWidth = Math.Max(
            1,
            (int)Math.Ceiling((plan.ContentSize.Width + WindowPadding * 2) * dpiScale));
        var pixelHeight = Math.Max(
            1,
            (int)Math.Ceiling((plan.ContentSize.Height + WindowPadding * 2) * dpiScale));
        var padding = PaddingPixels(dpiScale);
        return new LineSurfaceSize(pixelWidth, pixelHeight, padding, padding);
    }

    /// <summary>Rounded window padding in device pixels.</summary>
    internal static int PaddingPixels(double dpiScale) => (int)Math.Round(WindowPadding * dpiScale);
}

/// <summary>
/// Everything one line needs from the preparation math: the final style, its
/// layout plan, the animation settings, the optional translation style and the
/// clamped style opacity.
/// </summary>
internal sealed record LinePlan(
    LineStyle Style,
    LineLayoutPlan Plan,
    AnimationSettings Animation,
    TranslationStyle? Translation,
    double StyleOpacity);

/// <summary>
/// Device-pixel surface size plus the content offset inside it.
/// </summary>
internal readonly record struct LineSurfaceSize(int PixelWidth, int PixelHeight, int OffsetX, int OffsetY);
