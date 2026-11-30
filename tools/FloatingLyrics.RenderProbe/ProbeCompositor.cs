using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace FloatingLyrics.RenderProbe;

/// <summary>
/// One glyph baked exactly like the product does it: FormattedText geometry,
/// blue 1px outline, white fill, no glow, in a premultiplied Pbgra32 bitmap.
/// </summary>
internal sealed class BakedGlyph
{
    public required int Width { get; init; }

    public required int Height { get; init; }

    public required byte[] Pixels { get; init; }

    public required double Advance { get; init; }
}

/// <summary>
/// Probe-only custom compositor: projects each baked glyph quad through the
/// same <see cref="Matrix3D"/> the product uses, inverse-maps every destination
/// pixel with bilinear sampling and source-over premultiplied alpha, then
/// uploads the whole BGRA32 buffer with a single WritePixels call per frame.
/// </summary>
internal sealed class ProbeCompositor
{
    // The product bakes 3D lines at 2x DIP and scales the quad back down.
    private const double TextureScale = 2.0;
    private const double FontSize = 28.0;

    // Product default outline is 0.52; the spike brief asks for a 1px outline,
    // which DrawGeometry expresses as a Pen twice the ink width.
    private const double OutlineThickness = 1.0;

    private const double PerspectiveStrength = 0.6;
    private const double PitchDegrees = 5.0;
    private const double YawDegrees = 20.0;
    private const double RollDegrees = 2.0;

    // GlyphBitmapCache.ComputePadding with no glow.
    private const double Padding = 2.0;

    public const string DefaultLine = "你笑着说把爱渐渐放下会走更远又何必去改变";

    private readonly Glyph[] _glyphs;
    private readonly Matrix3D _projection;
    private readonly int _pixelWidth;
    private readonly int _pixelHeight;
    private readonly int _stride;

    public ProbeCompositor(
        IReadOnlyList<BakedGlyph> baked,
        double widthDip,
        double heightDip,
        double dpiX,
        double dpiY)
    {
        var list = new List<Glyph>(baked.Count);
        var cursor = 0.0;
        var maxHeight = 0.0;
        foreach (var bitmap in baked)
        {
            list.Add(new Glyph(bitmap, cursor, 0));
            cursor += bitmap.Advance;
            maxHeight = Math.Max(maxHeight, bitmap.Height);
        }

        _glyphs = [.. list];

        // Texture-space layout mirrors the product overlay: advances ignore the
        // transparent outline padding so adjacent glyph boxes may overlap.
        var layoutWidth = Math.Max(1, cursor + Padding * 2);
        var layoutHeight = Math.Max(1, maxHeight);
        var cx = layoutWidth / 2;
        var cy = layoutHeight / 2;
        var distance = Math.Max(1, layoutWidth * (3 - 2 * PerspectiveStrength));

        var matrix = Matrix3D.Identity;
        matrix.Append(Translation(-cx, -cy, 0));
        matrix.Append(Rotation(new Vector3D(1, 0, 0), PitchDegrees));
        matrix.Append(Rotation(new Vector3D(0, 1, 0), YawDegrees));
        matrix.Append(Rotation(new Vector3D(0, 0, 1), RollDegrees));
        matrix.Append(Translation(cx, cy, 0));

        // The perspective must be composed after the rotations, otherwise a
        // flat plane at z = 0 has no depth to foreshorten.
        var perspective = Matrix3D.Identity;
        perspective.M34 = -1.0 / distance;
        matrix.Append(perspective);

        // 2x texture back to DIPs, then centered in the window in device pixels.
        var scaleX = dpiX / TextureScale;
        var scaleY = dpiY / TextureScale;
        matrix.Append(new Matrix3D(
            scaleX, 0, 0, 0,
            0, scaleY, 0, 0,
            0, 0, 1, 0,
            0, 0, 0, 1));
        matrix.Append(Translation(
            widthDip * dpiX / 2 - cx * scaleX,
            heightDip * dpiY / 2 - cy * scaleY,
            0));
        _projection = matrix;

        _pixelWidth = Math.Max(1, (int)Math.Round(widthDip * dpiX));
        _pixelHeight = Math.Max(1, (int)Math.Round(heightDip * dpiY));
        _stride = _pixelWidth * 4;
        DpiScaleX = dpiX;
        DpiScaleY = dpiY;
    }

    public int PixelWidth => _pixelWidth;

    public int PixelHeight => _pixelHeight;

    public int Stride => _stride;

    public double DpiScaleX { get; }

    public double DpiScaleY { get; }

    public static IReadOnlyList<BakedGlyph> BakeLine(string text)
    {
        var glyphs = new BakedGlyph[text.Length];
        for (var i = 0; i < text.Length; i++)
        {
            glyphs[i] = Bake(text[i].ToString());
        }

        return glyphs;
    }

    /// <summary>
    /// Composites one frame into <paramref name="target"/>, a top-down
    /// premultiplied BGRA32 buffer of <see cref="Stride"/> x <see cref="PixelHeight"/>.
    /// </summary>
    public unsafe void Render(double timeSeconds, byte* target)
    {
        new Span<byte>(target, _stride * _pixelHeight).Clear();

        // A couple of texels of deterministic drift per glyph forces a full
        // recompose every frame; there is no pop animation in this probe.
        for (var i = 0; i < _glyphs.Length; i++)
        {
            var dx = 4.0 * Math.Sin(timeSeconds * 1.7 + i * 0.37);
            var dy = 2.5 * Math.Cos(timeSeconds * 1.13 + i * 0.53);
            DrawGlyph(_glyphs[i], dx, dy, target);
        }
    }

    private static BakedGlyph Bake(string text)
    {
        var typeface = new Typeface(
            new FontFamily("Yu Gothic"),
            FontStyles.Normal,
            FontWeights.Medium,
            FontStretches.Normal);
        var formatted = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            typeface,
            FontSize * TextureScale,
            Brushes.White,
            1.0);

        var widthDip = Math.Max(1, formatted.WidthIncludingTrailingWhitespace + Padding * 2);
        var heightDip = Math.Max(1, formatted.Height + Padding * 2);
        var pixelWidth = Math.Max(1, (int)Math.Ceiling(widthDip));
        var pixelHeight = Math.Max(1, (int)Math.Ceiling(heightDip));

        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            var geometry = formatted.BuildGeometry(new Point(Padding, Padding));
            if (geometry.CanFreeze)
            {
                geometry.Freeze();
            }

            var pen = new Pen(new SolidColorBrush(Color.FromRgb(0, 0, 255)), OutlineThickness * 2);
            pen.Freeze();
            context.DrawGeometry(null, pen, geometry);

            var fill = new SolidColorBrush(Colors.White);
            fill.Freeze();
            context.DrawGeometry(fill, null, geometry);
        }

        var target = new RenderTargetBitmap(pixelWidth, pixelHeight, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();

        var stride = pixelWidth * 4;
        var pixels = new byte[stride * pixelHeight];
        target.CopyPixels(pixels, stride, 0);

        return new BakedGlyph
        {
            Width = pixelWidth,
            Height = pixelHeight,
            Pixels = pixels,
            Advance = formatted.WidthIncludingTrailingWhitespace,
        };
    }

    private unsafe void DrawGlyph(Glyph glyph, double offsetX, double offsetY, byte* frame)
    {
        var bitmap = glyph.Bitmap;

        // Glyph placement in texture space, then the shared plane projection.
        var local = Translation(glyph.Left + offsetX, glyph.Top + offsetY, 0);
        local.Append(_projection);

        var p0 = Project(local, 0, 0);
        var p1 = Project(local, bitmap.Width, 0);
        var p2 = Project(local, bitmap.Width, bitmap.Height);
        var p3 = Project(local, 0, bitmap.Height);

        var minX = Math.Min(Math.Min(p0.X, p1.X), Math.Min(p2.X, p3.X));
        var maxX = Math.Max(Math.Max(p0.X, p1.X), Math.Max(p2.X, p3.X));
        var minY = Math.Min(Math.Min(p0.Y, p1.Y), Math.Min(p2.Y, p3.Y));
        var maxY = Math.Max(Math.Max(p0.Y, p1.Y), Math.Max(p2.Y, p3.Y));

        var x0 = Math.Max(0, (int)Math.Floor(minX));
        var x1 = Math.Min(_pixelWidth - 1, (int)Math.Ceiling(maxX));
        var y0 = Math.Max(0, (int)Math.Floor(minY));
        var y1 = Math.Min(_pixelHeight - 1, (int)Math.Ceiling(maxY));
        if (x1 < x0 || y1 < y0)
        {
            return;
        }

        // Invert the 3x3 homography that maps source (texture) coordinates to
        // destination pixels, so each destination pixel can look up its source.
        var a = local.M11;
        var b = local.M21;
        var c = local.OffsetX;
        var d = local.M12;
        var e = local.M22;
        var f = local.OffsetY;
        var g = local.M14;
        var h = local.M24;
        var k = local.M44;
        var determinant = a * (e * k - f * h) - b * (d * k - f * g) + c * (d * h - e * g);
        if (Math.Abs(determinant) < 1e-12)
        {
            return;
        }

        var inv = 1.0 / determinant;
        var ia = (e * k - f * h) * inv;
        var ib = (c * h - b * k) * inv;
        var ic = (b * f - c * e) * inv;
        var id = (f * g - d * k) * inv;
        var ie = (a * k - c * g) * inv;
        var iff = (c * d - a * f) * inv;
        var ig = (d * h - e * g) * inv;
        var ih = (b * g - a * h) * inv;
        var ik = (a * e - b * d) * inv;

        var source = bitmap.Pixels;
        var sourceWidth = bitmap.Width;
        var sourceHeight = bitmap.Height;
        var stride = _stride;

        for (var y = y0; y <= y1; y++)
        {
            var fy = y + 0.5;
            var row = y * stride;
            for (var x = x0; x <= x1; x++)
            {
                var fx = x + 0.5;
                var denominator = ig * fx + ih * fy + ik;
                if (Math.Abs(denominator) < 1e-9)
                {
                    continue;
                }

                var invDenominator = 1.0 / denominator;
                var u = (ia * fx + ib * fy + ic) * invDenominator;
                var v = (id * fx + ie * fy + iff) * invDenominator;
                if (u < 0 || v < 0 || u > sourceWidth || v > sourceHeight)
                {
                    continue;
                }

                // Bilinear sample in premultiplied space; texel centers sit at
                // half-pixel offsets, so shift back before splitting.
                var sx = u - 0.5;
                var sy = v - 0.5;
                var ix = (int)Math.Floor(sx);
                var iy = (int)Math.Floor(sy);
                var tx = sx - ix;
                var ty = sy - iy;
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

                var alpha = source[i00 + 3] * w00 + source[i10 + 3] * w10
                    + source[i01 + 3] * w01 + source[i11 + 3] * w11;
                if (alpha <= 0.5)
                {
                    continue;
                }

                var alphaByte = (int)alpha;
                if (alphaByte <= 0)
                {
                    continue;
                }

                if (alphaByte > 255)
                {
                    alphaByte = 255;
                }

                var blue = source[i00] * w00 + source[i10] * w10
                    + source[i01] * w01 + source[i11] * w11;
                var green = source[i00 + 1] * w00 + source[i10 + 1] * w10
                    + source[i01 + 1] * w01 + source[i11 + 1] * w11;
                var red = source[i00 + 2] * w00 + source[i10 + 2] * w10
                    + source[i01 + 2] * w01 + source[i11 + 2] * w11;

                var inverse = 255 - alphaByte;
                var destination = row + x * 4;
                frame[destination] = (byte)Math.Min(
                    255.0, blue + frame[destination] * inverse / 255.0);
                frame[destination + 1] = (byte)Math.Min(
                    255.0, green + frame[destination + 1] * inverse / 255.0);
                frame[destination + 2] = (byte)Math.Min(
                    255.0, red + frame[destination + 2] * inverse / 255.0);
                frame[destination + 3] = (byte)Math.Min(
                    255.0, alpha + frame[destination + 3] * inverse / 255.0);
            }
        }
    }

    private static Point Project(Matrix3D matrix, double x, double y)
    {
        var point = matrix.Transform(new Point4D(x, y, 0, 1));
        var w = Math.Abs(point.W) < 1e-9 ? 1e-9 : point.W;
        return new Point(point.X / w, point.Y / w);
    }

    private static Matrix3D Translation(double x, double y, double z)
    {
        var matrix = Matrix3D.Identity;
        matrix.Translate(new Vector3D(x, y, z));
        return matrix;
    }

    private static Matrix3D Rotation(Vector3D axis, double degrees)
    {
        var matrix = Matrix3D.Identity;
        matrix.Rotate(new Quaternion(axis, degrees));
        return matrix;
    }

    private sealed record Glyph(BakedGlyph Bitmap, double Left, double Top);
}
