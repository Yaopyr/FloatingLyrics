using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Materials;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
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

    // Safety margin added per side to the sampled mouse envelope, in DIP plus
    // a term proportional to the content diagonal and the squared angular step
    // of the envelope samples. Between two samples the projected bounds curve
    // by O(diagonal * step^2); the floor covers kink-localised peaks and the
    // diagonal term scales the guard with the line, so no interpolated pose
    // can leak past the content box.
    private const double EnvelopeGuardDip = 0.5;
    private const double EnvelopeStepGuardFactor = 0.25;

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

        // Glass mode replaces the composite glyph with two registered layers:
        // the shell overlay (placed as the glyph bitmap) and the fill mask. Both
        // bakes share the composite padding/pixel size/DPI, so the layout
        // numbers stay byte-for-byte the same as a Standard layout.
        var glass = style.RenderMode == GlyphRenderMode.Glass;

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
        var glyphMasks = glass ? new GlyphBitmap[unitCount] : null;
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
            var bitmap = glass
                ? cache.Get(unit.Text, glyphStyle, GlyphBitmapLayer.Shell)
                : cache.Get(unit.Text, glyphStyle);
            if (glyphMasks is not null)
            {
                glyphMasks[i] = cache.Get(unit.Text, glyphStyle, GlyphBitmapLayer.FillMask);
            }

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
            pose = PerspectiveLayout.RestPose(animation.PerspectiveStrength);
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
        GlyphBitmap? translationMask = null;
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
            translationBitmap = glass
                ? cache.Get(line.Translation!, glyphStyle, GlyphBitmapLayer.Shell)
                : cache.Get(line.Translation!, glyphStyle);
            if (glass)
            {
                translationMask = cache.Get(line.Translation!, glyphStyle, GlyphBitmapLayer.FillMask);
            }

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

        // With mouse parallax on, the content box has to hold every pose the
        // cursor can reach from the base pose. Project the envelope samples,
        // then widen the box symmetrically around the base projection: the
        // resting line keeps the exact centre it always had, and the extra room
        // is split evenly on both sides.
        var projectedBounds = contentProjected;
        if (animation.PerspectiveParallax)
        {
            var centerX = (contentProjected.Left + contentProjected.Right) / 2;
            var centerY = (contentProjected.Top + contentProjected.Bottom) / 2;
            var halfWidth = contentProjected.Width / 2;
            var halfHeight = contentProjected.Height / 2;
            var samples = PerspectiveLayout.EnvelopePoses(
                pose,
                animation.PerspectiveYawMax,
                animation.PerspectivePitchMax,
                layoutWidth,
                planeWidth,
                planeHeight,
                animation.PerspectiveParallaxAmount);
            foreach (var sample in samples)
            {
                var sampleMatrix = PerspectiveProjection.CreateMatrix(
                    layoutWidth,
                    layoutHeight,
                    layoutWidth,
                    planeWidth,
                    planeHeight,
                    sample,
                    pivotX,
                    pivotY);
                var sampleBounds = PerspectiveProjection.ProjectBounds(sampleMatrix, contentBounds);
                halfWidth = Math.Max(
                    halfWidth,
                    Math.Max(centerX - sampleBounds.Left, sampleBounds.Right - centerX));
                halfHeight = Math.Max(
                    halfHeight,
                    Math.Max(centerY - sampleBounds.Top, sampleBounds.Bottom - centerY));
            }

            // The samples bound every allowed pose up to the interpolation gap;
            // the guard closes that gap. It is in texture units here and scales
            // with the content diagonal and the squared angular step (the step
            // is in degrees converted to radians), plus a fixed DIP floor.
            var stepRadians = PerspectiveLayout.EnvelopeAngularStepDegrees(
                pose,
                animation.PerspectiveYawMax,
                animation.PerspectivePitchMax,
                animation.PerspectiveParallaxAmount) * (Math.PI / 180);
            var diagonal = Math.Sqrt(
                contentBounds.Width * contentBounds.Width
                + contentBounds.Height * contentBounds.Height);
            var guard = EnvelopeGuardDip * textureScale
                + EnvelopeStepGuardFactor * diagonal * stepRadians * stepRadians;
            halfWidth += guard;
            halfHeight += guard;
            projectedBounds = new Rect(
                centerX - halfWidth,
                centerY - halfHeight,
                halfWidth * 2,
                halfHeight * 2);
        }

        // The projection works in texture-scale units; the content size and the
        // window stay in DIPs.
        var contentSize = new Size(
            projectedBounds.Width / textureScale + Safety * 2,
            projectedBounds.Height / textureScale + Safety * 2);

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
                restingRotations[i],
                glyphMasks?[i]);
        }

        var translationLeft = translationBitmap is not null
            ? planeMarginX + Math.Max(0, (layoutWidth - translationBitmap.Width) / 2)
            : 0;
        var translationPlaneTop = translationBitmap is not null
            ? planeMarginY + translationTop
            : 0;

        // The final translation puts the base projection at the safety border.
        // With a mouse envelope it centres that projection inside the enlarged
        // content instead, splitting the extra room evenly; without one the
        // historical formula stays bit-for-bit (the base projection fills the
        // interior exactly).
        var viewOffsetX = Safety - contentProjected.Left / textureScale;
        var viewOffsetY = Safety - contentProjected.Top / textureScale;
        if (animation.PerspectiveParallax)
        {
            var interiorWidth = contentSize.Width - Safety * 2;
            var interiorHeight = contentSize.Height - Safety * 2;
            viewOffsetX = Safety
                + (interiorWidth - contentProjected.Width / textureScale) / 2
                - contentProjected.Left / textureScale;
            viewOffsetY = Safety
                + (interiorHeight - contentProjected.Height / textureScale) / 2
                - contentProjected.Top / textureScale;
        }

        // Plane space -> window content DIPs through the same chain the
        // per-frame matrix rebuild uses. In 2D the plane itself is the content,
        // so it maps without the plane-margin shift (0, 0) and an identity
        // projection.
        var planeToWindow = PerspectiveProjection.ComposePlaneToWindow(
            projection,
            perspective ? planeMarginX : 0,
            perspective ? planeMarginY : 0,
            textureScale,
            viewOffsetX,
            viewOffsetY);

        // The visible lyric rect in window-content DIPs: the layout rect under
        // the base pose. Mouse proximity and normalisation are measured against
        // it, so the transparent window padding and exit margin never count.
        var visibleRectDip = default(Rect);
        if (perspective)
        {
            visibleRectDip = ProjectRect(
                planeToWindow,
                new Rect(planeMarginX, planeMarginY, layoutWidth, layoutHeight));
        }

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
            contentSize,
            perspective,
            pose,
            pivotX,
            pivotY,
            viewOffsetX,
            viewOffsetY,
            visibleRectDip,
            translationMask);
    }

    private static Rect ProjectRect(Matrix3D matrix, Rect rect)
    {
        Point[] corners =
        [
            Map(matrix, rect.Left, rect.Top),
            Map(matrix, rect.Right, rect.Top),
            Map(matrix, rect.Right, rect.Bottom),
            Map(matrix, rect.Left, rect.Bottom),
        ];
        var minX = corners.Min(point => point.X);
        var minY = corners.Min(point => point.Y);
        var maxX = corners.Max(point => point.X);
        var maxY = corners.Max(point => point.Y);
        return new Rect(minX, minY, maxX - minX, maxY - minY);

        static Point Map(Matrix3D matrix, double x, double y)
        {
            var projected = matrix.Transform(new Point4D(x, y, 0, 1));
            var w = Math.Abs(projected.W) < 1e-9 ? 1 : projected.W;
            return new Point(projected.X / w, projected.Y / w);
        }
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
            dpi,
            style.Material,
            style.MaterialStrength)
    {
        RenderMode = style.RenderMode,
        Recipe = style.Recipe,
    };

    private static Color GetUnitColor(LineStyle style, int index) =>
        style.RandomColor && style.Palette.Count > 0
            ? style.Palette[index % style.Palette.Count]
            : style.BaseColor;

    private static double NextRandomUnit(Random random) => random.NextDouble() * 2 - 1;

    private static double NextJitter(Random random, double amplitude) =>
        amplitude <= 0 ? 0 : NextRandomUnit(random) * amplitude;
}
