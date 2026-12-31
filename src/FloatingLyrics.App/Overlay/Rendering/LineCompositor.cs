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
/// which is what <see cref="GlyphBitmapCache"/> bakes.
/// </summary>
public sealed class LineCompositor
{
    // Two subdivisions of the same line-space quad are considered parallel when
    // their endpoints land this close; device pixels are far coarser.
    private const double ParallelTolerance = 1e-6;

    // Unsung glyphs keep a fixed 45% opacity base (the "dim" state); the sung
    // side blends to full brightness. The wipe boundary is feathered over this
    // horizontal UV band around the unit's local progress. Both are fixed
    // constants, not configuration.
    private const double DimOpacity = 0.45;
    private const double WipeFeather = 0.18;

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
    public unsafe void Render(
        Span<byte> target,
        int stride,
        LineLayoutPlan plan,
        LineSample sample,
        double dpiScale,
        double surfaceOpacity,
        int offsetX = 0,
        int offsetY = 0)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(sample);
        ArgumentOutOfRangeException.ThrowIfLessThan(stride, _width * 4);
        var length = stride * _height;
        if (target.Length < length)
        {
            throw new ArgumentException("The target is smaller than its pixel size.", nameof(target));
        }

        target[..length].Clear();

        // The style opacity, the line exit fade and the glitch brightness wobble
        // belong to the whole layer, exactly like the old window-level opacity:
        // they are applied once over the finished buffer so overlapping glyphs
        // never compound the fade.
        var glitch = sample.Glitch;
        var layerOpacity = Math.Clamp(
            surfaceOpacity * sample.Opacity * Math.Clamp(glitch.Opacity, 0, 1),
            0,
            1);
        if (!(dpiScale > 0) || !(layerOpacity > 0))
        {
            return;
        }

        var planeSize = new Size(plan.PlaneWidth, plan.PlaneHeight);
        fixed (byte* targetPointer = target)
        {
            var count = Math.Min(plan.Glyphs.Count, sample.Glyphs.Length);
            for (var i = 0; i < count; i++)
            {
                var frame = sample.Glyphs[i];
                if (!frame.Visible || !(frame.Opacity > 0))
                {
                    continue;
                }

                var glyph = plan.Glyphs[i];
                var bounds = new Rect(
                    glyph.Left,
                    glyph.Top,
                    glyph.Bitmap.Width,
                    glyph.Bitmap.Height);
                RenderBitmap(
                    targetPointer,
                    stride,
                    glyph.Bitmap,
                    bounds,
                    frame,
                    planeSize,
                    plan.PlaneToWindow,
                    sample,
                    dpiScale,
                    offsetX,
                    offsetY);
            }

            // The translation shares the line transform but has its own fade, so
            // it is drawn as one extra quad with a synthetic frame.
            if (plan.Translation is { } translation && sample.TranslationOpacity > 0)
            {
                var bounds = new Rect(
                    plan.TranslationLeft,
                    plan.TranslationTop,
                    translation.Width,
                    translation.Height);
                var frame = new GlyphFrame(1, 0, 0, 0, sample.TranslationOpacity, true);
                RenderBitmap(
                    targetPointer,
                    stride,
                    translation,
                    bounds,
                    frame,
                    planeSize,
                    plan.PlaneToWindow,
                    sample,
                    dpiScale,
                    offsetX,
                    offsetY);
            }
        }

        if (glitch.Active)
        {
            // Screen-space passes touch the finished premultiplied line and run
            // in a fixed order, before the uniform layer fade.
            ApplyLineShift(target, stride, ToPixels(glitch.LineShiftDip, dpiScale));
            ApplySlices(target, stride, glitch.SliceShiftDip, glitch.Seed, dpiScale);
            ApplyChromaticSplit(target, stride, glitch.RgbSplitDip, dpiScale);
            ApplyNoise(target, stride, glitch.StaticAmount, glitch.Seed);
            ApplyScanlines(target, stride, glitch.ScanlineAmount);
        }

        if (layerOpacity < 1)
        {
            ApplyLayerOpacity(target, stride, layerOpacity);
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
    private void ApplyChromaticSplit(Span<byte> target, int stride, double splitDip, double dpiScale)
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
                row[destination] = blue;
                row[destination + 1] = _rowScratch[destination + 1];
                row[destination + 2] = red;
                row[destination + 3] = alpha;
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

    private unsafe void RenderBitmap(
        byte* target,
        int stride,
        GlyphBitmap bitmap,
        Rect bounds,
        GlyphFrame frame,
        Size planeSize,
        Matrix3D planeToWindow,
        LineSample line,
        double dpiScale,
        int offsetX,
        int offsetY)
    {
        var quad = GlyphQuad.Project(planeToWindow, bounds, frame, planeSize, line, dpiScale);
        var opacity = Math.Clamp(quad.Opacity, 0, 1);
        if (!quad.IsValid || !(opacity > 0))
        {
            // A corner at or behind the camera cannot be projected, so skip the
            // glyph instead of dividing by a negative W.
            return;
        }

        var topLeft = quad.TopLeft;
        var topRight = quad.TopRight;
        var bottomRight = quad.BottomRight;
        var bottomLeft = quad.BottomLeft;
        if (offsetX != 0 || offsetY != 0)
        {
            // The surface adds a transparent border around the content, so the
            // whole line is shifted into the padded pixel buffer.
            topLeft = new Point(topLeft.X + offsetX, topLeft.Y + offsetY);
            topRight = new Point(topRight.X + offsetX, topRight.Y + offsetY);
            bottomRight = new Point(bottomRight.X + offsetX, bottomRight.Y + offsetY);
            bottomLeft = new Point(bottomLeft.X + offsetX, bottomLeft.Y + offsetY);
        }

        Draw(target, stride, bitmap, topLeft, topRight, bottomRight, bottomLeft, opacity, frame.Fill);
    }

    private unsafe void Draw(
        byte* target,
        int stride,
        GlyphBitmap source,
        Point topLeft,
        Point topRight,
        Point bottomRight,
        Point bottomLeft,
        double opacity,
        double fill)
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
            Blit(target, stride, source, left, top, opacity, fill);
            return;
        }

        Sample(target, stride, source, topLeft, topRight, bottomRight, bottomLeft, x0, x1, y0, y1, opacity, fill);
    }

    private unsafe void Blit(
        byte* target,
        int stride,
        GlyphBitmap source,
        int left,
        int top,
        double opacity,
        double fill)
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
                    var uv = (x - left + 0.5) / source.PixelWidth;
                    var wipe = DimOpacity + (1 - DimOpacity) * WipeWeight(fill, uv);
                    Blend(
                        target + destinationRow + x * 4,
                        pixels[index] * wipe,
                        pixels[index + 1] * wipe,
                        pixels[index + 2] * wipe,
                        pixels[index + 3] * wipe,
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
        double opacity,
        double fill)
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

                    var wipe = DimOpacity + (1 - DimOpacity) * WipeWeight(fill, s / sourceWidth);
                    Blend(
                        target + row + x * 4,
                        blue * wipe,
                        green * wipe,
                        red * wipe,
                        alpha * wipe,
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

    /// <summary>
    /// Brightness weight in [0, 1] for a glyph pixel at horizontal UV
    /// <paramref name="uv"/> under local unit progress <paramref name="fill"/>.
    /// The sung side (UV ≤ fill) stays bright; the unsung side fades to the dim
    /// base across a <see cref="WipeFeather"/> smoothstep band around fill.
    /// </summary>
    private static double WipeWeight(double fill, double uv)
    {
        if (fill <= 0)
        {
            return 0;
        }

        if (fill >= 1)
        {
            return 1;
        }

        var half = WipeFeather / 2;
        var t = Math.Clamp((uv - (fill - half)) / WipeFeather, 0, 1);
        var smooth = t * t * (3 - 2 * t);
        return 1 - smooth;
    }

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
