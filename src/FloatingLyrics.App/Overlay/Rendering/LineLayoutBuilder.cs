using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using FloatingLyrics.Core.Lyrics;
using Color = System.Windows.Media.Color;
using Size = System.Windows.Size;

namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// Builds the immutable <see cref="LineLayoutPlan"/> for one lyric line. This is
/// a line-by-line port of the layout math that used to live in the WPF visual
/// tree, so the numbers (advance, space, jitter, plane margins, projection and
/// window content size) stay identical while the visual tree is replaced by a
/// software compositor.
/// </summary>
public static class LineLayoutBuilder
{
    private const double TranslationGap = 6;

    // Vertical gap between wrapped rows, in DIP.
    private const double WrapGap = 4;

    // Wrapped rows are deliberately staggered. The maximum shift is 32 DIP;
    // the two rows always land on opposite sides with at least 12 DIP each, so
    // they can never line up.
    private const double RowShift = 32;
    private const double MinRowShift = 12;

    // The window keeps this transparent border around the projected content so
    // the anti-aliased edge of the perspective plane is never clipped.
    private const double Safety = 4;

    // Covers the largest pop fly-in (120 DIP) so an animated glyph stays inside
    // the 3D texture; it belongs to the texture only, never to ContentSize.
    private const double ExitMargin = 112;

    /// <summary>
    /// Measures every unit, lays the glyphs out on the plane and derives the
    /// window content size plus the plane-to-window matrix.
    /// </summary>
    /// <param name="motionAllowed">
    /// Whether ambient float/shake can run; the caller passes
    /// <c>SystemParameters.ClientAreaAnimation</c>.
    /// </param>
    /// <param name="random">
    /// Feeds the 3D pose and the per-glyph jitter; tests pass a seeded instance.
    /// </param>
    public static LineLayoutPlan Build(
        LyricLine line,
        LineStyle style,
        GlyphBitmapCache cache,
        AnimationSettings animation,
        TranslationStyle? translation,
        TextMeasurer measurer,
        Random random,
        bool motionAllowed,
        double maxContentWidthDip = 0,
        int maxRows = 0)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(style);
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(animation);
        ArgumentNullException.ThrowIfNull(measurer);
        ArgumentNullException.ThrowIfNull(random);

        // Either 3D switch enables the 3D pipeline: the 2x texture density,
        // the exit margin and the plane margins. Only with both off does the
        // line keep the legacy flat 1x path.
        var perspective = animation.Perspective3D || animation.PerspectiveParallax;

        // 3D lines are rasterized at roughly one texel per DIP and then sampled
        // twice (plane texture and perspective pose), so the plane is built at
        // 2x DIP; PlaneToWindow scales it back down to keep the on-screen size.
        var textureScale = perspective ? 2.0 : 1.0;

        // LineStyleFactory always fills DpiScale; a bare style falls back to the
        // nominal 96 DPI scale instead of touching a Visual for the real one.
        var dpi = style.DpiScale > 0 ? style.DpiScale : 1.0;
        var padding = GlyphBitmapCache.ComputePadding(
            CreateGlyphStyle(style, style.BaseColor, style.FontSize * textureScale, style.Weight, dpi));

        // First pass: measure every unit and derive its advance from the leading
        // space plus the glyph box only. The baked bitmap's transparent
        // glow/outline padding stays out of the advance so that padding can
        // overlap instead of widening every line.
        var unitCount = line.Units.Count;
        var glyphBitmaps = new GlyphBitmap[unitCount];
        var spaceWidths = new double[unitCount];
        var advanceWidths = new double[unitCount];
        var baseHeights = new double[unitCount];
        var variation = Math.Clamp(style.GlyphSizeVariation, 0, 0.3);

        for (var i = 0; i < unitCount; i++)
        {
            var unit = line.Units[i];
            // Each unit is baked at its own deterministic size; quantization
            // keeps the value stable so the bitmap cache key recomputes exactly.
            var factor = variation > 0
                ? GlyphSizeRandom.Factor(style.GlyphSizeSeed, i, variation)
                : 1;

            // Only PerCharacter quantizes the per-unit font; WholeLine/Off keep
            // the exact configured size (as in 1.4.2).
            var dipFont = variation > 0
                ? GlyphSizeRandom.QuantizeFontSize(style.FontSize * factor)
                : style.FontSize;
            var glyphStyle = CreateGlyphStyle(
                style,
                GetUnitColor(style, i),
                dipFont * textureScale,
                style.Weight,
                dpi);
            var metrics = measurer.Measure(unit.Text, glyphStyle);
            var spaceWidth = unit.SpaceBefore ? measurer.Measure(" ", glyphStyle).Width : 0;
            var bitmap = cache.Get(unit.Text, glyphStyle);

            glyphBitmaps[i] = bitmap;
            spaceWidths[i] = spaceWidth;
            advanceWidths[i] = spaceWidth + metrics.Width;

            // Size the image by its device pixels over the bake DPI so one
            // texel maps to one screen pixel.
            baseHeights[i] = bitmap.Height;
        }

        PerspectivePose pose;
        if (animation.Perspective3D)
        {
            pose = PerspectiveLayout.Resolve(
                animation.PerspectiveYawMax,
                animation.PerspectivePitchMax,
                animation.PerspectiveRollMax,
                animation.PerspectiveStrength,
                0.35 + random.NextDouble() * 0.65,
                NextRandomUnit(random),
                NextRandomUnit(random));
        }
        else if (animation.PerspectiveParallax)
        {
            // Parallax alone starts from a flat (zero-angle) pose that keeps
            // the configured perspective strength, and it must branch before
            // Resolve so the jitter below reads the same random stream as the
            // flat path.
            pose = new PerspectivePose(
                0,
                0,
                0,
                Math.Clamp(animation.PerspectiveStrength, 0, 1));
        }
        else
        {
            pose = default;
        }

        // Second pass: the per-glyph jitter. It is sampled before the plane
        // margins are known, in the same per-unit order as the original
        // constructor (left, top, resting rotation).
        var jitterX = new double[unitCount];
        var jitterY = new double[unitCount];
        var restingRotations = new double[unitCount];
        for (var i = 0; i < unitCount; i++)
        {
            jitterX[i] = NextJitter(random, animation.JitterPixels) * textureScale;
            jitterY[i] = NextJitter(random, animation.JitterPixels) * textureScale;
            restingRotations[i] = NextJitter(random, animation.JitterDegrees);
        }

        var glyphHeight = padding * 2;
        foreach (var height in baseHeights)
        {
            glyphHeight = Math.Max(glyphHeight, height);
        }

        // A long line is wrapped into rows at the configured visible width
        // instead of shrinking the whole line until every glyph is tiny. The
        // limit includes the fixed safety margin; the bitmap padding is removed
        // from the row width because layout width includes it.
        var maxLayoutWidth = maxContentWidthDip > 0
            ? Math.Max(1, (maxContentWidthDip - Safety * 2) * textureScale)
            : double.PositiveInfinity;
        var maxRowAdvance = Math.Max(1, maxLayoutWidth - padding * 2);
        var rows = LineWrap.Balance(advanceWidths, maxRowAdvance, maxRows);
        var rowIndexes = new int[unitCount];
        var rowCursors = new double[unitCount];
        var rowOffsets = new double[rows.Count];
        var rowShiftPixels = rows.Count > 1 ? RowShift * textureScale : 0;
        var rowDirection = GlyphSizeRandom.Unit(style.GlyphSizeSeed, 5000) < 0.5 ? -1 : 1;
        var maxRowWidth = 0.0;
        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            var row = rows[rowIndex];
            var cursor = 0.0;
            for (var i = row.Start; i < row.End; i++)
            {
                rowIndexes[i] = rowIndex;
                rowCursors[i] = cursor;
                cursor += advanceWidths[i];
            }

            // The rows alternate sides and each keeps a minimum magnitude, so
            // two wrapped rows are guaranteed to be visibly staggered instead
            // of accidentally landing at the same x.
            var magnitude = MinRowShift
                + GlyphSizeRandom.Unit(style.GlyphSizeSeed, 4096 + rowIndex) * (RowShift - MinRowShift);
            rowOffsets[rowIndex] = rows.Count > 1
                ? (rowIndex % 2 == 0 ? -rowDirection : rowDirection) * magnitude * textureScale
                : 0;
            maxRowWidth = Math.Max(maxRowWidth, cursor);
        }

        var rowCount = Math.Max(0, rows.Count - 1);
        var rowStride = glyphHeight + WrapGap * textureScale;
        var textHeight = rowCount * rowStride + glyphHeight;
        var translationTop = textHeight + TranslationGap * textureScale;
        GlyphBitmap? translationBitmap = null;
        var translationWidth = 0.0;
        var translationOpacity = 0.0;
        if (translation is not null && !string.IsNullOrWhiteSpace(line.Translation))
        {
            var translationFontSize = Math.Max(
                8,
                style.FontSize * Math.Max(0.1, translation.Scale) * textureScale);
            var glyphStyle = CreateGlyphStyle(
                style,
                style.BaseColor,
                translationFontSize,
                FontWeights.Normal,
                dpi);
            translationBitmap = cache.Get(line.Translation!, glyphStyle);

            // A long translation must widen the line instead of being clipped.
            translationWidth = translationBitmap.Width;
            translationOpacity = Math.Clamp(translation.Opacity, 0, 1);
        }

        var layoutWidth = Math.Max(maxRowWidth + padding * 2, translationWidth);
        var layoutHeight = translationBitmap is not null
            ? translationTop + translationBitmap.Height
            : textHeight;

        // The plane is the texture behind the 3D quad, so it must cover the
        // exit animations; otherwise the texture clips them. This margin belongs
        // to the texture only, not to ContentSize, so the window padding hides
        // it and font-budget sizing stays untouched.
        var exitMargin = ExitMargin * textureScale;
        var exitMarginX = perspective ? exitMargin : 0;
        var exitMarginY = perspective ? exitMargin : 0;
        var floatMargin = Math.Clamp(animation.FloatAmplitude, 0, 16) * textureScale;
        var shakeMargin = Math.Clamp(animation.ShakeAmplitude, 0, 8) * textureScale;
        var motionMarginX = motionAllowed
            ? floatMargin * 0.6 + shakeMargin + 4 * textureScale + layoutWidth * 0.012
            : 0;
        var motionMarginY = motionAllowed
            ? floatMargin + shakeMargin + 4 * textureScale + layoutHeight * 0.012
            : 0;

        // The rotations turn around a seeded off-center pivot. It stays out of
        // the margins: the layout rect already encloses every glyph, and
        // projecting that rect's four corners bounds every interior point even
        // after the whole space rotates around any pivot, so neither the texture
        // nor the window needs extra room for it.
        var (pivotX, pivotY) = perspective
            ? PerspectiveProjection.ResolvePivot(style.GlyphSizeSeed, layoutWidth, layoutHeight)
            : (layoutWidth / 2, layoutHeight / 2);

        var planeMarginX = motionMarginX + exitMarginX;
        var planeMarginY = motionMarginY + exitMarginY;
        var planeWidth = layoutWidth + planeMarginX * 2;
        var planeHeight = layoutHeight + planeMarginY * 2;

        // Content bounds exclude the exit margin (it only feeds the viewport) so
        // exit motion can extend into the window padding. In 3D the projected
        // bounds are centered on the layout, so PlaneToWindow shifts the plane
        // margin back out before projecting.
        var contentBounds = perspective
            ? new Rect(
                -motionMarginX,
                -motionMarginY,
                layoutWidth + motionMarginX * 2,
                layoutHeight + motionMarginY * 2)
            : new Rect(0, 0, planeWidth, planeHeight);
        var projection = perspective
            ? PerspectiveProjection.CreateMatrix(
                layoutWidth,
                layoutHeight,
                layoutWidth,
                planeWidth,
                planeHeight,
                pose,
                pivotX,
                pivotY)
            : Matrix3D.Identity;
        var contentProjected = PerspectiveProjection.ProjectBounds(projection, contentBounds);

        // The projection works in texture-scale units; the content size and the
        // window stay in DIPs.
        var contentSize = new Size(
            contentProjected.Width / textureScale + Safety * 2,
            contentProjected.Height / textureScale + Safety * 2);

        var glyphs = new GlyphPlacement[unitCount];
        for (var i = 0; i < unitCount; i++)
        {
            // Per-character sizes are centered on the line's tallest glyph; the
            // uniform sizes of WholeLine/Off keep the old top alignment so
            // mixed-height units do not shift vertically.
            var top = planeMarginY + rowIndexes[i] * rowStride + jitterY[i];
            if (variation > 0)
            {
                top += (glyphHeight - baseHeights[i]) / 2;
            }

            glyphs[i] = new GlyphPlacement(
                i,
                glyphBitmaps[i],
                planeMarginX
                    + rowShiftPixels
                    + rowCursors[i]
                    + rowOffsets[rowIndexes[i]]
                    + spaceWidths[i]
                    + jitterX[i],
                top,
                restingRotations[i]);
        }

        var translationLeft = translationBitmap is not null
            ? planeMarginX + Math.Max(0, (layoutWidth - translationBitmap.Width) / 2)
            : 0;
        var translationPlaneTop = translationBitmap is not null
            ? planeMarginY + translationTop
            : 0;

        // Plane space -> window content DIPs:
        //   1. in 3D, shift the plane margin away so the layout occupies
        //      [0, layout] like the projected content bounds,
        //   2. apply the perspective matrix (same one as the old 3D quad),
        //   3. shrink the 2x texture back to DIPs,
        //   4. move the projected bounds to the safety offset.
        // In 2D the plane itself is the content, so it maps without a shift.
        var planeToWindow = Matrix3D.Identity;
        if (perspective)
        {
            planeToWindow.Translate(new Vector3D(-planeMarginX, -planeMarginY, 0));
        }

        planeToWindow.Append(projection);
        if (textureScale != 1)
        {
            var inverse = 1 / textureScale;
            planeToWindow.Append(new Matrix3D(
                inverse, 0, 0, 0,
                0, inverse, 0, 0,
                0, 0, 1, 0,
                0, 0, 0, 1));
        }

        planeToWindow.Translate(new Vector3D(
            Safety - contentProjected.Left / textureScale,
            Safety - contentProjected.Top / textureScale,
            0));

        return new LineLayoutPlan(
            glyphs,
            translationBitmap,
            translationLeft,
            translationPlaneTop,
            translationOpacity,
            layoutWidth,
            layoutHeight,
            planeWidth,
            planeHeight,
            planeMarginX,
            planeMarginY,
            textureScale,
            planeToWindow,
            contentSize);
    }

    private static GlyphStyle CreateGlyphStyle(
        LineStyle style,
        Color color,
        double fontSize,
        FontWeight weight,
        double dpi) => new(
            style.FontFamily,
            fontSize,
            weight,
            color,
            style.OutlineColor,
            style.OutlineThickness,
            style.GlowStrength,
            dpi);

    private static Color GetUnitColor(LineStyle style, int index) =>
        style.RandomColor && style.Palette.Count > 0
            ? style.Palette[index % style.Palette.Count]
            : style.BaseColor;

    private static double NextRandomUnit(Random random) => random.NextDouble() * 2 - 1;

    private static double NextJitter(Random random, double amplitude) =>
        amplitude <= 0 ? 0 : NextRandomUnit(random) * amplitude;
}
