using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using FloatingLyrics.App.Overlay.Rendering;

namespace FloatingLyrics.App.Tests.Overlay;

/// <summary>
/// Covers the software compositor that turns one <see cref="LineSample"/> into
/// a premultiplied BGRA32 buffer: quad projection, integer blits, bilinear
/// sampling and source-over alpha.
/// </summary>
public class LineCompositorTests
{
    [StaFact]
    public void IdentityQuad_PaintsTheSourceRectAtTheOrigin()
    {
        var bitmap = CreateBitmap(4, 4, white: true);
        var compositor = new LineCompositor(16, 16);
        var pixels = new byte[16 * 16 * 4];

        compositor.Render(pixels, 16 * 4, CreateGlyphPlan(bitmap), CreateGlyphSample(), dpiScale: 1, surfaceOpacity: 1);

        AssertPixel(pixels, 16, 0, 0, 255, 255, 255, 255);
        AssertPixel(pixels, 16, 3, 3, 255, 255, 255, 255);
        AssertPixel(pixels, 16, 4, 4, 0, 0, 0, 0);
    }

    [StaFact]
    public void DpiScaleTwo_ExpandsTheQuadToDevicePixels()
    {
        var bitmap = CreateBitmap(4, 4, white: true);
        var compositor = new LineCompositor(16, 16);
        var pixels = new byte[16 * 16 * 4];

        compositor.Render(pixels, 16 * 4, CreateGlyphPlan(bitmap), CreateGlyphSample(), dpiScale: 2, surfaceOpacity: 1);

        AssertPixel(pixels, 16, 0, 0, 255, 255, 255, 255);
        AssertPixel(pixels, 16, 7, 7, 255, 255, 255, 255);
        AssertPixel(pixels, 16, 3, 3, 255, 255, 255, 255);
        AssertPixel(pixels, 16, 8, 8, 0, 0, 0, 0);
    }

    [StaFact]
    public void HalfOpacity_ProducesPremultipliedHalfWhite()
    {
        var bitmap = CreateBitmap(4, 4, white: true);
        var compositor = new LineCompositor(16, 16);
        var pixels = new byte[16 * 16 * 4];

        compositor.Render(
            pixels,
            16 * 4,
            CreateGlyphPlan(bitmap),
            CreateGlyphSample(glyphOpacity: 0.5),
            dpiScale: 1,
            surfaceOpacity: 1);

        var index = (1 * 16 + 1) * 4;
        for (var channel = 0; channel < 4; channel++)
        {
            Assert.InRange(pixels[index + channel], (byte)127, (byte)128);
        }
    }

    [StaFact]
    public void QuadOutsideTheBuffer_WritesNothing()
    {
        var bitmap = CreateBitmap(4, 4, white: true);
        var compositor = new LineCompositor(16, 16);
        var pixels = new byte[16 * 16 * 4];

        compositor.Render(
            pixels,
            16 * 4,
            CreateGlyphPlan(bitmap, left: -100, top: -100),
            CreateGlyphSample(),
            dpiScale: 1,
            surfaceOpacity: 1);

        Assert.All(pixels, value => Assert.Equal(0, value));
    }

    [StaFact]
    public void RotatedQuad_ProjectsToExpectedCorners()
    {
        // A 4x4 source rotated 90 degrees about its centre, inside an 8x8 plane.
        var quad = GlyphQuad.Project(
            Matrix3D.Identity,
            new Rect(0, 0, 4, 4),
            new GlyphFrame(Scale: 1, Rotation: 90, OffsetX: 0, OffsetY: 0, Opacity: 1, Visible: true),
            new Size(8, 8),
            CreateLine(),
            dpiScale: 1);

        Assert.Equal(4, quad.Corners[0].X, 6);
        Assert.Equal(0, quad.Corners[0].Y, 6);
        Assert.Equal(4, quad.Corners[1].X, 6);
        Assert.Equal(4, quad.Corners[1].Y, 6);
        Assert.Equal(0, quad.Corners[2].X, 6);
        Assert.Equal(4, quad.Corners[2].Y, 6);
        Assert.Equal(0, quad.Corners[3].X, 6);
        Assert.Equal(0, quad.Corners[3].Y, 6);
        Assert.Equal(1, quad.Opacity, 6);
    }

    [StaFact]
    public void ScaledRotatedQuad_WithGlyphOffset_ProjectsToExpectedCorners()
    {
        // Hand-computed expectation, independent of the implementation.
        // Bitmap rect (10,20,4,2) has centre (12,21). Each corner is first
        // scaled by 2 about that centre and rotated 90 degrees, where 90°
        // maps (x, y) to (-y, x); then the glyph offset (5,-3) is added:
        //   TL (10,20): d=(-2,-1)*2=(-4,-2) -> ( 2,-4) + centre=(14,17) + offset=(19,14)
        //   TR (14,20): d=( 2,-1)*2=( 4,-2) -> ( 2, 4) + centre=(14,25) + offset=(19,22)
        //   BR (14,22): d=( 2, 1)*2=( 4, 2) -> (-2, 4) + centre=(10,25) + offset=(15,22)
        //   BL (10,22): d=(-2, 1)*2=(-4, 2) -> (-2,-4) + centre=(10,17) + offset=(15,14)
        // The 40x40 layout is centred at (20,20), the line transform is
        // identity and PlaneToWindow is identity at dpiScale 1, so the plane
        // points are the final device-pixel corners.
        var quad = GlyphQuad.Project(
            Matrix3D.Identity,
            new Rect(10, 20, 4, 2),
            new GlyphFrame(Scale: 2, Rotation: 90, OffsetX: 5, OffsetY: -3, Opacity: 1, Visible: true),
            new Size(40, 40),
            CreateLine(),
            dpiScale: 1);

        AssertCorner(quad.Corners[0], 19, 14);
        AssertCorner(quad.Corners[1], 19, 22);
        AssertCorner(quad.Corners[2], 15, 22);
        AssertCorner(quad.Corners[3], 15, 14);
    }

    [StaFact]
    public void ExitOffset_IsAppliedBeforeScaleAndRotation()
    {
        // Scatter/reverse use the old transform group { move, scale, rotate },
        // so a corner maps to Rotate(Scale(p - centre + offset)) + centre. The
        // 55px displacement is shrunk by 0.55 and rotated by 30 degrees instead
        // of travelling 55px at the resting scale.
        var frame = new GlyphFrame(
            Scale: 0.55,
            Rotation: 30,
            OffsetX: 55,
            OffsetY: 0,
            Opacity: 1,
            Visible: true,
            TransformOffset: true);
        var quad = GlyphQuad.Project(
            Matrix3D.Identity,
            new Rect(10, 20, 4, 2),
            frame,
            new Size(40, 40),
            CreateLine(),
            dpiScale: 1);

        var radians = 30 * Math.PI / 180;
        var cos = Math.Cos(radians);
        var sin = Math.Sin(radians);
        (double X, double Y)[] points = [(10, 20), (14, 20), (14, 22), (10, 22)];
        for (var i = 0; i < points.Length; i++)
        {
            var px = (points[i].X - 12 + 55) * 0.55;
            var py = (points[i].Y - 21) * 0.55;
            AssertCorner(quad.Corners[i], 12 + px * cos - py * sin, 21 + px * sin + py * cos);
        }
    }

    [StaFact]
    public void FlyInOffset_StaysAfterTheScaleAndRotation()
    {
        // The pop fly-in translates the finished rotated glyph, so the offset
        // is added last and is not scaled or rotated.
        var frame = new GlyphFrame(
            Scale: 0.5,
            Rotation: 0,
            OffsetX: 10,
            OffsetY: 20,
            Opacity: 1,
            Visible: true);
        var quad = GlyphQuad.Project(
            Matrix3D.Identity,
            new Rect(10, 20, 4, 2),
            frame,
            new Size(40, 40),
            CreateLine(),
            dpiScale: 1);

        AssertCorner(quad.Corners[0], 21, 40.5);
    }

    [StaFact]
    public void QuadBehindTheCamera_IsInvalid()
    {
        // M14 = -0.01 makes W = 1 - x/100, so a glyph past x = 100 lands behind
        // the camera and must be culled rather than divided by a negative W.
        var projection = new Matrix3D(
            1, 0, 0, -0.01,
            0, 1, 0, 0,
            0, 0, 1, 0,
            0, 0, 0, 1);
        var quad = GlyphQuad.Project(
            projection,
            new Rect(200, 0, 4, 2),
            new GlyphFrame(Scale: 1, Rotation: 0, OffsetX: 0, OffsetY: 0, Opacity: 1, Visible: true),
            new Size(400, 20),
            CreateLine(),
            dpiScale: 1);

        Assert.False(quad.IsValid);
    }

    [StaFact]
    public void OverlappingGlyphs_ReceiveTheLayerOpacityOnce()
    {
        var bitmap = CreateBitmap(4, 4, white: true);
        var plan = new LineLayoutPlan(
            [
                new GlyphPlacement(0, bitmap, 0, 0, 0),
                new GlyphPlacement(1, bitmap, 2, 0, 0),
            ],
            null,
            0,
            0,
            0,
            6,
            4,
            6,
            4,
            0,
            0,
            1,
            Matrix3D.Identity,
            new Size(6, 4));
        var sample = new LineSample(
            [
                new GlyphFrame(1, 0, 0, 0, 1, true),
                new GlyphFrame(1, 0, 0, 0, 1, true),
            ],
            0,
            0,
            0,
            1,
            1,
            0);
        var compositor = new LineCompositor(16, 16);
        var pixels = new byte[16 * 16 * 4];

        compositor.Render(pixels, 16 * 4, plan, sample, dpiScale: 1, surfaceOpacity: 0.5);

        // The overlap is opaque before the layer fade, so it must land on the
        // same single 50% fade as the non-overlapping pixel, not on 75%.
        for (var channel = 0; channel < 4; channel++)
        {
            Assert.InRange(pixels[(0 * 16 + 2) * 4 + channel], (byte)127, (byte)128);
            Assert.InRange(pixels[(0 * 16 + 0) * 4 + channel], (byte)127, (byte)128);
        }
    }

    [StaFact]
    public void LineScale_IsAppliedAfterLineTranslation()
    {
        // Layout centre at (100, 0): the point at plane x=120 is shifted by 20
        // and only then shrunk by 0.5, so 100 + (20 + 20) * 0.5 = 120.
        var quad = GlyphQuad.Project(
            Matrix3D.Identity,
            new Rect(120, 0, 0, 0),
            new GlyphFrame(Scale: 1, Rotation: 0, OffsetX: 0, OffsetY: 0, Opacity: 1, Visible: true),
            new Size(200, 0),
            new LineSample([], 20, 0, 0, 0.5, 1, 0),
            dpiScale: 1);

        Assert.All(quad.Corners, corner =>
        {
            Assert.Equal(120, corner.X, 6);
            Assert.Equal(0, corner.Y, 6);
        });
    }

    [StaFact]
    public void TransparentBitmap_LeavesTheBufferClear()
    {
        var bitmap = CreateBitmap(4, 4, white: false);
        var compositor = new LineCompositor(16, 16);
        var pixels = new byte[16 * 16 * 4];

        compositor.Render(pixels, 16 * 4, CreateGlyphPlan(bitmap), CreateGlyphSample(), dpiScale: 1, surfaceOpacity: 1);

        Assert.All(pixels, value => Assert.Equal(0, value));
    }

    [StaFact]
    public void TranslationBitmap_RendersAtItsPlanePosition()
    {
        var translation = CreateBitmap(4, 4, white: true);
        var plan = new LineLayoutPlan(
            [],
            translation,
            10,
            20,
            1,
            20,
            32,
            20,
            32,
            0,
            0,
            1,
            Matrix3D.Identity,
            new Size(20, 32));
        var sample = new LineSample([], 0, 0, 0, 1, 1, TranslationOpacity: 1);
        var compositor = new LineCompositor(32, 32);
        var pixels = new byte[32 * 32 * 4];

        compositor.Render(pixels, 32 * 4, plan, sample, dpiScale: 1, surfaceOpacity: 1);

        AssertPixel(pixels, 32, 10, 20, 255, 255, 255, 255);
        AssertPixel(pixels, 32, 13, 23, 255, 255, 255, 255);
        AssertPixel(pixels, 32, 9, 20, 0, 0, 0, 0);
    }

    private static BitmapSource CreateBitmap(int width, int height, bool white)
    {
        var stride = width * 4;
        var pixels = new byte[stride * height];
        if (white)
        {
            for (var i = 0; i < pixels.Length; i += 4)
            {
                // Pbgra32 opaque white: B, G, R, A.
                pixels[i] = 255;
                pixels[i + 1] = 255;
                pixels[i + 2] = 255;
                pixels[i + 3] = 255;
            }
        }

        var bitmap = BitmapSource.Create(
            width,
            height,
            96,
            96,
            PixelFormats.Pbgra32,
            null,
            pixels,
            stride);
        bitmap.Freeze();
        return bitmap;
    }

    private static LineLayoutPlan CreateGlyphPlan(
        BitmapSource bitmap,
        double left = 0,
        double top = 0)
    {
        var width = Math.Max(bitmap.Width, left + bitmap.Width);
        var height = Math.Max(bitmap.Height, top + bitmap.Height);
        return new LineLayoutPlan(
            [new GlyphPlacement(0, bitmap, left, top, 0)],
            null,
            0,
            0,
            0,
            width,
            height,
            width,
            height,
            0,
            0,
            1,
            Matrix3D.Identity,
            new Size(width, height));
    }

    private static LineSample CreateGlyphSample(double glyphOpacity = 1) =>
        new(
            [new GlyphFrame(1, 0, 0, 0, glyphOpacity, true)],
            0,
            0,
            0,
            1,
            1,
            0);

    private static LineSample CreateLine() => new([], 0, 0, 0, 1, 1, 0);

    private static void AssertCorner(Point corner, double x, double y)
    {
        Assert.Equal(x, corner.X, 6);
        Assert.Equal(y, corner.Y, 6);
    }

    private static void AssertPixel(
        byte[] pixels,
        int width,
        int x,
        int y,
        byte blue,
        byte green,
        byte red,
        byte alpha)
    {
        var index = (y * width + x) * 4;
        Assert.Equal(blue, pixels[index]);
        Assert.Equal(green, pixels[index + 1]);
        Assert.Equal(red, pixels[index + 2]);
        Assert.Equal(alpha, pixels[index + 3]);
    }
}
