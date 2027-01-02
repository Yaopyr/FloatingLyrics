using System.Windows;
using System.Windows.Media.Media3D;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// Software compositor for one lyric line: turns a <see cref="LineSample"/> and
/// its <see cref="LineLayoutPlan"/> into a top-down premultiplied BGRA32 frame
/// inside a caller-provided buffer (the layered window's DIB), so rendering
/// never allocates a line-sized managed array. The algorithm is a port of the
/// measured RenderProbe compositor: project every bitmap quad through the same
/// plane matrix, inverse-map each destination pixel with bilinear sampling and
/// blend premultiplied source-over. Glyph pixels must be premultiplied BGRA32,
/// which is what <see cref="GlyphBitmapCache"/> bakes. For the glass material
/// the compositor additionally produces the two registered software layers of
/// a frame — the white fill mask and the shell overlay — through
/// <see cref="RenderGlass"/>, which shares every transform and screen-space
/// pass with the normal render.
/// </summary>
public sealed class LineCompositor
{
    // Two subdivisions of the same line-space quad are considered parallel when
    // their endpoints land this close; device pixels are far coarser.
    private const double ParallelTolerance = 1e-6;

    private readonly int _width;
    private readonly int _height;

    // One line-sized row reused by the horizontal glitch passes so a frame
    // never allocates; the passes run one after another, never concurrently.
    private readonly byte[] _rowScratch;

    public LineCompositor(int pixelWidth, int pixelHeight)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelWidth, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelHeight, 1);

        _width = pixelWidth;
        _height = pixelHeight;
        _rowScratch = new byte[pixelWidth * 4];
    }

    /// <summary>
    /// Composites one frame into <paramref name="target"/>. Every call repaints
    /// the whole buffer, so nothing from the previous frame can leak through
    /// when a line shrinks or a glyph disappears.
    /// </summary>
    /// <param name="target">
    /// Top-down premultiplied BGRA32 destination, normally the layered window's
    /// DIB span; at least <paramref name="stride"/> * height bytes.
    /// </param>
    /// <param name="stride">Bytes per destination row; at least width * 4.</param>
    /// <param name="plan">Immutable layout of the line.</param>
    /// <param name="sample">Per-frame glyph and line transforms.</param>
    /// <param name="dpiScale">Window DIP to device pixel scale.</param>
    /// <param name="surfaceOpacity">
    /// Configured style opacity; applied once over the finished buffer together
    /// with <see cref="LineSample.Opacity"/>, like the old window opacity.
    /// </param>
    /// <param name="offsetX">Device-pixel offset of the content inside the surface.</param>
    /// <param name="offsetY">Device-pixel offset of the content inside the surface.</param>
    /// <param name="planeToWindowOverride">
    /// Optional per-frame matrix substituted for <see cref="LineLayoutPlan.PlaneToWindow"/>
    /// (mouse parallax only changes the pose, never the layout). Null keeps the
    /// plan's own matrix.
    /// </param>
    public unsafe void Render(
        Span<byte> target,
        int stride,
        LineLayoutPlan plan,
        LineSample sample,
        double dpiScale,
        double surfaceOpacity,
        int offsetX = 0,
        int offsetY = 0,
        Matrix3D? planeToWindowOverride = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(sample);
        ValidateBuffer(target, stride, nameof(target));
        target[..(stride * _height)].Clear();

        // The style opacity, the line exit fade and the glitch brightness wobble
        // belong to the whole layer, exactly like the old window-level opacity:
        // they are applied once over the finished buffer so overlapping glyphs
        // never compound the fade.
        var glitch = sample.Glitch;
        var layerOpacity = LayerOpacity(sample, surfaceOpacity);
        if (!(dpiScale > 0) || !(layerOpacity > 0))
        {
            return;
        }

        var planeSize = new Size(plan.PlaneWidth, plan.PlaneHeight);
        var planeToWindow = planeToWindowOverride ?? plan.PlaneToWindow;
        fixed (byte* targetPointer = target)
        {
            foreach (var item in ProjectQuads(
                         plan,
                         sample,
                         planeSize,
                         planeToWindow,
                         dpiScale,
                         offsetX,
                         offsetY))
            {
                Draw(targetPointer, stride, item.Bitmap, item.Quad);
            }
        }

        if (glitch.Active)
        {
            // Screen-space passes touch the finished premultiplied line and run
            // in a fixed order, before the uniform layer fade.
            ApplyGlitch(target, stride, glitch, dpiScale, whiteMask: false);
        }

        if (layerOpacity < 1)
        {
            ApplyLayerOpacity(target, stride, layerOpacity);
        }
    }

    /// <summary>
    /// Glass-mode twin of <see cref="Render"/>: composites the two software
    /// layers of one glass frame into caller-provided buffers in a single pass.
    /// <paramref name="overlay"/> receives the glass shell overlay (outer
    /// stroke, glow, tint, clear-coat highlight; no opaque fill) and
    /// <paramref name="mask"/> the white fill-coverage mask. Every glyph quad is
    /// projected once and drawn into both buffers, and both buffers take the
    /// same glitch passes and layer fade, so the layers stay registered under
    /// per-unit pops, 3D poses, mouse parallax, jitter, opacity/fades, glitch
    /// and exit effects. The overlay output is byte-identical to
    /// <see cref="Render"/> on the same plan (a glass plan carries the shell as
    /// its glyph bitmap). The mask output's alpha channel is byte-identical to
    /// <see cref="Render"/> on a plan built from the mask bitmaps, and it stays
    /// pure white premultiplied (R = G = B = A) through every pass.
    /// </summary>
    /// <param name="mask">Top-down premultiplied BGRA32 fill mask layer.</param>
    /// <param name="maskStride">Bytes per mask row; at least width * 4.</param>
    /// <param name="overlay">Top-down premultiplied BGRA32 shell overlay layer.</param>
    /// <param name="overlayStride">Bytes per overlay row; at least width * 4.</param>
    /// <remarks>
    /// The plan must be a glass layout: every glyph (and the translation, when
    /// present) needs a mask bitmap next to its shell overlay bitmap, and the
    /// two bitmaps must share the same pixel size. The two targets must not
    /// alias each other. Invalid plans and buffers throw before either target
    /// is touched.
    /// </remarks>
    public unsafe void RenderGlass(
        Span<byte> mask,
        int maskStride,
        Span<byte> overlay,
        int overlayStride,
        LineLayoutPlan plan,
        LineSample sample,
        double dpiScale,
        double surfaceOpacity,
        int offsetX = 0,
        int offsetY = 0,
        Matrix3D? planeToWindowOverride = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(sample);
        ValidateBuffer(mask, maskStride, nameof(mask));
        ValidateBuffer(overlay, overlayStride, nameof(overlay));
        ValidateGlassPlan(plan);

        mask[..(maskStride * _height)].Clear();
        overlay[..(overlayStride * _height)].Clear();

        var glitch = sample.Glitch;
        var layerOpacity = LayerOpacity(sample, surfaceOpacity);
        if (!(dpiScale > 0) || !(layerOpacity > 0))
        {
            return;
        }

        var planeSize = new Size(plan.PlaneWidth, plan.PlaneHeight);
        var planeToWindow = planeToWindowOverride ?? plan.PlaneToWindow;
        fixed (byte* maskPointer = mask)
        fixed (byte* overlayPointer = overlay)
        {
            foreach (var item in ProjectQuads(
                         plan,
                         sample,
                         planeSize,
                         planeToWindow,
                         dpiScale,
                         offsetX,
                         offsetY))
            {
                // One projected quad feeds both layers, so the mask and the
                // overlay share the exact placement, scale and rotation.
                Draw(overlayPointer, overlayStride, item.Bitmap, item.Quad);
                if (item.Mask is { } layerMask)
                {
                    Draw(maskPointer, maskStride, layerMask, item.Quad);
                }
            }
        }

        if (glitch.Active)
        {
            // The overlay takes the standard pass; the mask takes the same pass
            // with the colour split re-normalised to a white mask. Line shift,
            // slices, static and scanlines hit identical pixels in both layers.
            ApplyGlitch(overlay, overlayStride, glitch, dpiScale, whiteMask: false);
            ApplyGlitch(mask, maskStride, glitch, dpiScale, whiteMask: true);
        }

        if (layerOpacity < 1)
        {
            ApplyLayerOpacity(overlay, overlayStride, layerOpacity);
            ApplyLayerOpacity(mask, maskStride, layerOpacity);
        }
    }

    private void ValidateBuffer(Span<byte> buffer, int stride, string parameterName)
    {
        if (stride < _width * 4)
        {
            throw new ArgumentOutOfRangeException(
                nameof(stride),
                stride,
                "The stride is smaller than the pixel width.");
        }

        if (buffer.Length < stride * _height)
        {
            throw new ArgumentException("The target is smaller than its pixel size.", parameterName);
        }
    }

    private static void ValidateGlassPlan(LineLayoutPlan plan)
    {
        foreach (var glyph in plan.Glyphs)
        {
            if (glyph.Mask is null)
            {
                throw new ArgumentException(
                    "The layout plan has no glass layers; lay the line out in the Glass render mode.",
                    nameof(plan));
            }

            if (glyph.Mask.PixelWidth != glyph.Bitmap.PixelWidth
                || glyph.Mask.PixelHeight != glyph.Bitmap.PixelHeight)
            {
                throw new ArgumentException(
                    "A glass mask and its shell overlay must share the same pixel size.",
                    nameof(plan));
            }
        }

        if (plan.Translation is null)
        {
            if (plan.TranslationMask is not null)
            {
                throw new ArgumentException(
                    "A translation mask needs a translation overlay.",
                    nameof(plan));
            }

            return;
        }

        if (plan.TranslationMask is null)
        {
            throw new ArgumentException(
                "The layout plan has no glass mask for its translation.",
                nameof(plan));
        }

        if (plan.TranslationMask.PixelWidth != plan.Translation.PixelWidth
            || plan.TranslationMask.PixelHeight != plan.Translation.PixelHeight)
        {
            throw new ArgumentException(
                "The translation mask and its shell overlay must share the same pixel size.",
                nameof(plan));
        }
    }

    private static double LayerOpacity(LineSample sample, double surfaceOpacity)
    {
        // The style opacity, the line exit fade and the glitch brightness wobble
        // belong to the whole layer, exactly like the old window-level opacity:
        // they are applied once over the finished buffer so overlapping glyphs
        // never compound the fade.
        var glitch = sample.Glitch;
        return Math.Clamp(
            surfaceOpacity * sample.Opacity * Math.Clamp(glitch.Opacity, 0, 1),
            0,
            1);
    }

    /// <summary>
    /// Applies the ordered screen-space glitch passes to one finished
    /// premultiplied layer. <paramref name="whiteMask"/> keeps a fill mask pure
    /// white by re-normalising the colour split.
    /// </summary>
    private void ApplyGlitch(Span<byte> target, int stride, in GlitchFrame glitch, double dpiScale, bool whiteMask)
    {
        ApplyLineShift(target, stride, ToPixels(glitch.LineShiftDip, dpiScale));
        ApplySlices(target, stride, glitch.SliceShiftDip, glitch.Seed, dpiScale);
        ApplyChromaticSplit(target, stride, glitch.RgbSplitDip, dpiScale, whiteMask);
        ApplyNoise(target, stride, glitch.StaticAmount, glitch.Seed);
        ApplyScanlines(target, stride, glitch.ScanlineAmount);
    }

    /// <summary>
    /// One projected glyph (or translation) quad: the overlay/composite bitmap,
    /// the fill mask (glass plans only) and the projected screen quad.
    /// </summary>
    private readonly record struct ProjectedQuad(GlyphBitmap Bitmap, GlyphBitmap? Mask, ScreenQuad Quad);

    /// <summary>
    /// Allocation-free enumerator over every visible glyph and the translation
    /// of a frame. It owns the one copy of the per-glyph loop semantics: skip
    /// invisible or fully faded frames, build the bitmap bounds in plane space,
    /// project them with the frame's pose and yield the quad. Render draws the
    /// composite bitmap, RenderGlass draws the overlay bitmap into its layer and
    /// the mask bitmap into the mask layer from the very same quad, so the
    /// standard and glass paths can never drift apart.
    /// </summary>
    private static ProjectedQuadEnumerator ProjectQuads(
        LineLayoutPlan plan,
        LineSample sample,
        Size planeSize,
        Matrix3D planeToWindow,
        double dpiScale,
        int offsetX,
        int offsetY) =>
        new(plan, sample, planeSize, planeToWindow, dpiScale, offsetX, offsetY);

    private struct ProjectedQuadEnumerator
    {
        private readonly LineLayoutPlan _plan;
        private readonly LineSample _sample;
        private readonly Size _planeSize;
        private readonly Matrix3D _planeToWindow;
        private readonly double _dpiScale;
        private readonly int _offsetX;
        private readonly int _offsetY;
        private readonly int _count;
        private int _index;
        private bool _translationVisited;
        private ProjectedQuad _current;

        public ProjectedQuadEnumerator(
            LineLayoutPlan plan,
            LineSample sample,
            Size planeSize,
            Matrix3D planeToWindow,
            double dpiScale,
            int offsetX,
            int offsetY)
        {
            _plan = plan;
            _sample = sample;
            _planeSize = planeSize;
            _planeToWindow = planeToWindow;
            _dpiScale = dpiScale;
            _offsetX = offsetX;
            _offsetY = offsetY;
            _count = Math.Min(plan.Glyphs.Count, sample.Glyphs.Length);
            _index = 0;
            _translationVisited = false;
            _current = default;
        }

        public ProjectedQuad Current => _current;

        public ProjectedQuadEnumerator GetEnumerator() => this;

        public bool MoveNext()
        {
            while (_index < _count)
            {
                var frame = _sample.Glyphs[_index];
                var glyph = _plan.Glyphs[_index];
                _index++;
                if (!frame.Visible || !(frame.Opacity > 0))
                {
                    continue;
                }

                var bounds = new Rect(
                    glyph.Left,
                    glyph.Top,
                    glyph.Bitmap.Width,
                    glyph.Bitmap.Height);
                if (TryProject(bounds, frame, _planeSize, _planeToWindow, _sample, _dpiScale, _offsetX, _offsetY, out var quad))
                {
                    _current = new ProjectedQuad(glyph.Bitmap, glyph.Mask, quad);
                    return true;
                }
            }

            // The translation shares the line transform but has its own fade, so
            // it is drawn as one extra quad with a synthetic frame.
            if (!_translationVisited)
            {
                _translationVisited = true;
                if (_plan.Translation is { } translation && _sample.TranslationOpacity > 0)
                {
                    var bounds = new Rect(
                        _plan.TranslationLeft,
                        _plan.TranslationTop,
                        translation.Width,
                        translation.Height);
                    var frame = new GlyphFrame(1, 0, 0, 0, _sample.TranslationOpacity, true);
                    if (TryProject(bounds, frame, _planeSize, _planeToWindow, _sample, _dpiScale, _offsetX, _offsetY, out var quad))
                    {
                        _current = new ProjectedQuad(translation, _plan.TranslationMask, quad);
                        return true;
                    }
                }
            }

            return false;
        }
    }

    /// <summary>
    /// Rounds a screen-space DIP distance to whole device pixels.
    /// </summary>
    private static int ToPixels(double dip, double dpiScale) =>
        (int)Math.Round(dip * dpiScale);

    /// <summary>
    /// Slides every row of the line by the same horizontal offset, filling the
    /// uncovered edge with transparent pixels.
    /// </summary>
    private void ApplyLineShift(Span<byte> target, int stride, int shift)
    {
        if (shift == 0)
        {
            return;
        }

        for (var y = 0; y < _height; y++)
        {
            var row = target.Slice(y * stride, _width * 4);
            row.CopyTo(_rowScratch);
            ShiftRow(row, shift);
        }
    }

    /// <summary>
    /// Shifts horizontal bands of the line by different offsets. The band
    /// heights and offsets are derived from the glitch seed, and an active
    /// slice always moves at least one device pixel.
    /// </summary>
    private void ApplySlices(
        Span<byte> target,
        int stride,
        double sliceShiftDip,
        int seed,
        double dpiScale)
    {
        if (!(sliceShiftDip > 0))
        {
            return;
        }

        var maxShift = Math.Max(1, ToPixels(sliceShiftDip, dpiScale));
        var y = 0;
        var band = 0;
        while (y < _height)
        {
            var hash = Hash(band, 0, seed);
            var bandHeight = 8 + (int)(hash % 21u);
            var magnitude = 1 + (int)((hash >> 8) % (uint)maxShift);
            var shift = ((hash >> 16) & 1) == 0 ? magnitude : -magnitude;
            var end = Math.Min(_height, y + bandHeight);
            for (; y < end; y++)
            {
                var row = target.Slice(y * stride, _width * 4);
                row.CopyTo(_rowScratch);
                ShiftRow(row, shift);
            }

            band++;
        }
    }

    /// <summary>
    /// Copies one scratch row into <paramref name="row"/> at
    /// <paramref name="shift"/>, leaving transparent pixels where the source
    /// falls outside the line.
    /// </summary>
    private void ShiftRow(Span<byte> row, int shift)
    {
        for (var x = 0; x < _width; x++)
        {
            var destination = x * 4;
            var sourceX = x - shift;
            if (sourceX >= 0 && sourceX < _width)
            {
                var source = sourceX * 4;
                row[destination] = _rowScratch[source];
                row[destination + 1] = _rowScratch[source + 1];
                row[destination + 2] = _rowScratch[source + 2];
                row[destination + 3] = _rowScratch[source + 3];
            }
            else
            {
                row[destination] = 0;
                row[destination + 1] = 0;
                row[destination + 2] = 0;
                row[destination + 3] = 0;
            }
        }
    }

    /// <summary>
    /// Splits the colour channels horizontally: red samples from the left, blue
    /// from the right and green stays put. Alpha becomes the largest of the
    /// three sources so premultiplied colours stay at or below alpha.
    /// </summary>
    private void ApplyChromaticSplit(Span<byte> target, int stride, double splitDip, double dpiScale, bool whiteMask)
    {
        var shift = ToPixels(splitDip, dpiScale);
        if (shift == 0)
        {
            return;
        }

        for (var y = 0; y < _height; y++)
        {
            var row = target.Slice(y * stride, _width * 4);
            row.CopyTo(_rowScratch);
            for (var x = 0; x < _width; x++)
            {
                var left = x - shift;
                var right = x + shift;
                var red = left >= 0 && left < _width ? _rowScratch[left * 4 + 2] : (byte)0;
                var blue = right >= 0 && right < _width ? _rowScratch[right * 4] : (byte)0;
                var alpha = _rowScratch[x * 4 + 3];
                if (left >= 0 && left < _width)
                {
                    alpha = Math.Max(alpha, _rowScratch[left * 4 + 3]);
                }

                if (right >= 0 && right < _width)
                {
                    alpha = Math.Max(alpha, _rowScratch[right * 4 + 3]);
                }

                var destination = x * 4;
                if (whiteMask)
                {
                    // A fill mask stays pure white: the split only widens its
                    // alpha the same way it widens the overlay's alpha.
                    row[destination] = alpha;
                    row[destination + 1] = alpha;
                    row[destination + 2] = alpha;
                    row[destination + 3] = alpha;
                }
                else
                {
                    row[destination] = blue;
                    row[destination + 1] = _rowScratch[destination + 1];
                    row[destination + 2] = red;
                    row[destination + 3] = alpha;
                }
            }
        }
    }

    /// <summary>
    /// Clears a seeded fraction of the pixels to transparent, which reads as
    /// static texture.
    /// </summary>
    private void ApplyNoise(Span<byte> target, int stride, double amount, int seed)
    {
        var threshold = Math.Clamp(amount, 0, 1);
        if (!(threshold > 0))
        {
            return;
        }

        for (var y = 0; y < _height; y++)
        {
            var row = target.Slice(y * stride, _width * 4);
            for (var x = 0; x < _width; x++)
            {
                if (UnitHash(x, y, seed) < threshold)
                {
                    var index = x * 4;
                    row[index] = 0;
                    row[index + 1] = 0;
                    row[index + 2] = 0;
                    row[index + 3] = 0;
                }
            }
        }
    }

    /// <summary>
    /// Darkens every third row, including its alpha, so the layer reads as a
    /// CRT scanline pattern without breaking premultiplication.
    /// </summary>
    private void ApplyScanlines(Span<byte> target, int stride, double amount)
    {
        var strength = Math.Clamp(amount, 0, 1) * 0.6;
        if (!(strength > 0))
        {
            return;
        }

        var factor = 1 - strength;
        for (var y = 0; y < _height; y += 3)
        {
            var row = target.Slice(y * stride, _width * 4);
            for (var i = 0; i < row.Length; i++)
            {
                row[i] = ToByte(row[i] * factor);
            }
        }
    }

    /// <summary>
    /// Integer hash used by the slice bands and the noise pattern; every
    /// component is mixed so neighbouring pixels and bands scatter.
    /// </summary>
    private static uint Hash(int x, int y, int seed)
    {
        unchecked
        {
            var hash = (uint)x * 374761393u
                + (uint)y * 668265263u
                + (uint)seed * 2246822519u;
            hash = (hash ^ (hash >> 13)) * 1274126177u;
            return hash ^ (hash >> 16);
        }
    }

    /// <summary>
    /// Maps <see cref="Hash"/> to [0, 1) so it can be compared to an amount.
    /// </summary>
    private static double UnitHash(int x, int y, int seed) =>
        Hash(x, y, seed) * (1.0 / 4294967296.0);

    /// <summary>
    /// Multiplies the finished premultiplied buffer by one uniform opacity, so
    /// the style and exit fades behave like the old window-level opacity instead
    /// of compounding where glyph boxes overlap.
    /// </summary>
    private void ApplyLayerOpacity(Span<byte> target, int stride, double opacity)
    {
        for (var y = 0; y < _height; y++)
        {
            var row = target.Slice(y * stride, stride);
            for (var i = 0; i < row.Length; i++)
            {
                row[i] = ToByte(row[i] * opacity);
            }
        }
    }

    /// <summary>
    /// Projects one glyph (or translation) quad into device pixels with the
    /// per-glyph, line and plane transforms, adding the surface offset. False
    /// when the frame is hidden, fully transparent or a corner lands at or
    /// behind the camera (so glyphs are skipped instead of dividing by a
    /// negative W).
    /// </summary>
    private static bool TryProject(
        Rect bounds,
        in GlyphFrame frame,
        Size planeSize,
        Matrix3D planeToWindow,
        LineSample line,
        double dpiScale,
        int offsetX,
        int offsetY,
        out ScreenQuad quad)
    {
        var projected = GlyphQuad.Project(planeToWindow, bounds, frame, planeSize, line, dpiScale);
        var opacity = Math.Clamp(projected.Opacity, 0, 1);
        if (!projected.IsValid || !(opacity > 0))
        {
            quad = default;
            return false;
        }

        var topLeft = projected.TopLeft;
        var topRight = projected.TopRight;
        var bottomRight = projected.BottomRight;
        var bottomLeft = projected.BottomLeft;
        if (offsetX != 0 || offsetY != 0)
        {
            // The surface adds a transparent border around the content, so the
            // whole line is shifted into the padded pixel buffer.
            topLeft = new Point(topLeft.X + offsetX, topLeft.Y + offsetY);
            topRight = new Point(topRight.X + offsetX, topRight.Y + offsetY);
            bottomRight = new Point(bottomRight.X + offsetX, bottomRight.Y + offsetY);
            bottomLeft = new Point(bottomLeft.X + offsetX, bottomLeft.Y + offsetY);
        }

        quad = new ScreenQuad(topLeft, topRight, bottomRight, bottomLeft, opacity);
        return true;
    }

    private unsafe void Draw(byte* target, int stride, GlyphBitmap source, in ScreenQuad quad) =>
        Draw(target, stride, source, quad.TopLeft, quad.TopRight, quad.BottomRight, quad.BottomLeft, quad.Opacity);

    private unsafe void Draw(
        byte* target,
        int stride,
        GlyphBitmap source,
        Point topLeft,
        Point topRight,
        Point bottomRight,
        Point bottomLeft,
        double opacity)
    {
        var minX = Math.Min(Math.Min(topLeft.X, topRight.X), Math.Min(bottomRight.X, bottomLeft.X));
        var maxX = Math.Max(Math.Max(topLeft.X, topRight.X), Math.Max(bottomRight.X, bottomLeft.X));
        var minY = Math.Min(Math.Min(topLeft.Y, topRight.Y), Math.Min(bottomRight.Y, bottomLeft.Y));
        var maxY = Math.Max(Math.Max(topLeft.Y, topRight.Y), Math.Max(bottomRight.Y, bottomLeft.Y));

        if (!(maxX > 0) || !(maxY > 0) || !(minX < _width) || !(minY < _height))
        {
            return;
        }

        var x0 = (int)Math.Floor(Math.Max(0.0, minX));
        var y0 = (int)Math.Floor(Math.Max(0.0, minY));
        var x1 = (int)Math.Ceiling(Math.Min(_width - 1.0, maxX));
        var y1 = (int)Math.Ceiling(Math.Min(_height - 1.0, maxY));
        if (x1 < x0 || y1 < y0)
        {
            return;
        }

        // Only a quad that lands exactly on device pixels at 1:1 needs no
        // resampling. Any other scale (1.25x/1.5x DPI included) goes through the
        // bilinear path, matching the old WPF sampling instead of replicating
        // texels and hardening glyph edges.
        if (TryGetPixelAligned(topLeft, topRight, bottomRight, bottomLeft, source, out var left, out var top))
        {
            Blit(target, stride, source, left, top, opacity);
            return;
        }

        Sample(target, stride, source, topLeft, topRight, bottomRight, bottomLeft, x0, x1, y0, y1, opacity);
    }

    private unsafe void Blit(
        byte* target,
        int stride,
        GlyphBitmap source,
        int left,
        int top,
        double opacity)
    {
        var x0 = Math.Max(0, left);
        var y0 = Math.Max(0, top);
        var x1 = Math.Min(_width, left + source.PixelWidth);
        var y1 = Math.Min(_height, top + source.PixelHeight);
        if (x1 <= x0 || y1 <= y0)
        {
            return;
        }

        fixed (byte* pixels = source.Pixels)
        {
            for (var y = y0; y < y1; y++)
            {
                var sourceRow = (y - top) * source.PixelWidth * 4;
                var destinationRow = y * stride;
                for (var x = x0; x < x1; x++)
                {
                    var index = sourceRow + (x - left) * 4;
                    Blend(
                        target + destinationRow + x * 4,
                        pixels[index],
                        pixels[index + 1],
                        pixels[index + 2],
                        pixels[index + 3],
                        opacity);
                }
            }
        }
    }

    private unsafe void Sample(
        byte* target,
        int stride,
        GlyphBitmap source,
        Point topLeft,
        Point topRight,
        Point bottomRight,
        Point bottomLeft,
        int x0,
        int x1,
        int y0,
        int y1,
        double opacity)
    {
        if (!TryCreateInverse(topLeft, topRight, bottomRight, bottomLeft, out var inverse))
        {
            return;
        }

        var sourceWidth = source.PixelWidth;
        var sourceHeight = source.PixelHeight;
        fixed (byte* pixels = source.Pixels)
        {
            for (var y = y0; y <= y1; y++)
            {
                var fy = y + 0.5;
                var row = y * stride;
                for (var x = x0; x <= x1; x++)
                {
                    var fx = x + 0.5;
                    var denominator = inverse.G * fx + inverse.H * fy + inverse.K;
                    if (Math.Abs(denominator) < 1e-12)
                    {
                        continue;
                    }

                    var inverseDenominator = 1.0 / denominator;
                    var s = (inverse.A * fx + inverse.B * fy + inverse.C) * inverseDenominator;
                    var t = (inverse.D * fx + inverse.E * fy + inverse.F) * inverseDenominator;
                    if (s < 0 || s > 1 || t < 0 || t > 1)
                    {
                        continue;
                    }

                    var u = s * sourceWidth;
                    var v = t * sourceHeight;

                    // Bilinear sample in premultiplied space. Texel centres sit
                    // at half-pixel offsets, so shift back before splitting.
                    var sampleX = u - 0.5;
                    var sampleY = v - 0.5;
                    var ix = (int)Math.Floor(sampleX);
                    var iy = (int)Math.Floor(sampleY);
                    var tx = sampleX - ix;
                    var ty = sampleY - iy;
                    var ix0 = ix < 0 ? 0 : (ix >= sourceWidth ? sourceWidth - 1 : ix);
                    var ix1 = ix + 1 < 0 ? 0 : (ix + 1 >= sourceWidth ? sourceWidth - 1 : ix + 1);
                    var iy0 = iy < 0 ? 0 : (iy >= sourceHeight ? sourceHeight - 1 : iy);
                    var iy1 = iy + 1 < 0 ? 0 : (iy + 1 >= sourceHeight ? sourceHeight - 1 : iy + 1);

                    var i00 = (iy0 * sourceWidth + ix0) * 4;
                    var i10 = (iy0 * sourceWidth + ix1) * 4;
                    var i01 = (iy1 * sourceWidth + ix0) * 4;
                    var i11 = (iy1 * sourceWidth + ix1) * 4;
                    var w00 = (1 - tx) * (1 - ty);
                    var w10 = tx * (1 - ty);
                    var w01 = (1 - tx) * ty;
                    var w11 = tx * ty;

                    var alpha = pixels[i00 + 3] * w00 + pixels[i10 + 3] * w10
                        + pixels[i01 + 3] * w01 + pixels[i11 + 3] * w11;
                    if (alpha <= 0.5)
                    {
                        continue;
                    }

                    var blue = pixels[i00] * w00 + pixels[i10] * w10
                        + pixels[i01] * w01 + pixels[i11] * w11;
                    var green = pixels[i00 + 1] * w00 + pixels[i10 + 1] * w10
                        + pixels[i01 + 1] * w01 + pixels[i11 + 1] * w11;
                    var red = pixels[i00 + 2] * w00 + pixels[i10 + 2] * w10
                        + pixels[i01 + 2] * w01 + pixels[i11 + 2] * w11;

                    Blend(
                        target + row + x * 4,
                        blue,
                        green,
                        red,
                        alpha,
                        opacity);
                }
            }
        }
    }

    /// <summary>
    /// Premultiplied source-over: the source colours and alpha are scaled by the
    /// frame opacity, then the destination is attenuated by the remaining alpha.
    /// </summary>
    private static unsafe void Blend(
        byte* destination,
        double blue,
        double green,
        double red,
        double alpha,
        double opacity)
    {
        var scaledAlpha = alpha * opacity;
        if (scaledAlpha < 0.5)
        {
            return;
        }

        var alphaByte = (int)(scaledAlpha + 0.5);
        if (alphaByte > 255)
        {
            alphaByte = 255;
        }

        var inverse = 255 - alphaByte;
        destination[0] = ToByte(blue * opacity + destination[0] * inverse / 255.0);
        destination[1] = ToByte(green * opacity + destination[1] * inverse / 255.0);
        destination[2] = ToByte(red * opacity + destination[2] * inverse / 255.0);
        destination[3] = ToByte(scaledAlpha + destination[3] * inverse / 255.0);
    }

    private static byte ToByte(double value) => (byte)Math.Min(255.0, value + 0.5);

    private static bool TryGetPixelAligned(
        Point topLeft,
        Point topRight,
        Point bottomRight,
        Point bottomLeft,
        GlyphBitmap source,
        out int left,
        out int top)
    {
        left = 0;
        top = 0;

        if (Math.Abs(topLeft.Y - topRight.Y) > ParallelTolerance
            || Math.Abs(bottomLeft.Y - bottomRight.Y) > ParallelTolerance
            || Math.Abs(topLeft.X - bottomLeft.X) > ParallelTolerance
            || Math.Abs(topRight.X - bottomRight.X) > ParallelTolerance)
        {
            return false;
        }

        var width = topRight.X - topLeft.X;
        var height = bottomRight.Y - topLeft.Y;
        if (!(width > 0) || !(height > 0))
        {
            return false;
        }

        if (Math.Abs(width / source.PixelWidth - 1) > ParallelTolerance
            || Math.Abs(height / source.PixelHeight - 1) > ParallelTolerance)
        {
            return false;
        }

        var roundedLeft = Math.Round(topLeft.X);
        var roundedTop = Math.Round(topLeft.Y);
        if (Math.Abs(topLeft.X - roundedLeft) > ParallelTolerance
            || Math.Abs(topLeft.Y - roundedTop) > ParallelTolerance)
        {
            return false;
        }

        left = (int)roundedLeft;
        top = (int)roundedTop;
        return true;
    }

    /// <summary>
    /// Builds the inverse of the homography that maps the unit square to the
    /// destination quad, so a destination pixel can look up its source position.
    /// </summary>
    private static bool TryCreateInverse(
        Point topLeft,
        Point topRight,
        Point bottomRight,
        Point bottomLeft,
        out Homography inverse)
    {
        var p0 = topLeft;
        var p1 = topRight;
        var p2 = bottomRight;
        var p3 = bottomLeft;

        var dx1 = p1.X - p2.X;
        var dx2 = p3.X - p2.X;
        var dy1 = p1.Y - p2.Y;
        var dy2 = p3.Y - p2.Y;
        var skewX = p0.X - p1.X + p2.X - p3.X;
        var skewY = p0.Y - p1.Y + p2.Y - p3.Y;

        double a;
        double b;
        double c;
        double d;
        double e;
        double f;
        double g;
        double h;

        if (Math.Abs(skewX) < 1e-12 && Math.Abs(skewY) < 1e-12)
        {
            // Affine quad: the third row stays (0, 0, 1).
            a = p1.X - p0.X;
            b = p3.X - p0.X;
            c = p0.X;
            d = p1.Y - p0.Y;
            e = p3.Y - p0.Y;
            f = p0.Y;
            g = 0;
            h = 0;
        }
        else
        {
            var skewDet = dx1 * dy2 - dx2 * dy1;
            if (Math.Abs(skewDet) < 1e-12)
            {
                inverse = default;
                return false;
            }

            g = (skewX * dy2 - dx2 * skewY) / skewDet;
            h = (dx1 * skewY - skewX * dy1) / skewDet;
            a = p1.X - p0.X + g * p1.X;
            b = p3.X - p0.X + h * p3.X;
            c = p0.X;
            d = p1.Y - p0.Y + g * p1.Y;
            e = p3.Y - p0.Y + h * p3.Y;
            f = p0.Y;
        }

        // Inverse of the 3x3 matrix [[a, b, c], [d, e, f], [g, h, 1]].
        var determinant = a * (e - f * h) - b * (d - f * g) + c * (d * h - e * g);
        if (Math.Abs(determinant) < 1e-12)
        {
            inverse = default;
            return false;
        }

        var inv = 1.0 / determinant;
        inverse = new Homography(
            (e - f * h) * inv,
            (c * h - b) * inv,
            (b * f - c * e) * inv,
            (f * g - d) * inv,
            (a - c * g) * inv,
            (c * d - a * f) * inv,
            (d * h - e * g) * inv,
            (b * g - a * h) * inv,
            (a * e - b * d) * inv);
        return true;
    }

    /// <summary>Device-pixel destination quad of one bitmap plus its opacity.</summary>
    private readonly record struct ScreenQuad(
        Point TopLeft,
        Point TopRight,
        Point BottomRight,
        Point BottomLeft,
        double Opacity);

    private readonly record struct Homography(
        double A,
        double B,
        double C,
        double D,
        double E,
        double F,
        double G,
        double H,
        double K);
}
