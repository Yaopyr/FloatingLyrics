using System.Windows;
using System.Windows.Media.Media3D;
using FloatingLyrics.App.Overlay;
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

        AssertCorner(quad.TopLeft, 4, 0);
        AssertCorner(quad.TopRight, 4, 4);
        AssertCorner(quad.BottomRight, 0, 4);
        AssertCorner(quad.BottomLeft, 0, 0);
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

        AssertCorner(quad.TopLeft, 19, 14);
        AssertCorner(quad.TopRight, 19, 22);
        AssertCorner(quad.BottomRight, 15, 22);
        AssertCorner(quad.BottomLeft, 15, 14);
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
        Point[] corners = [quad.TopLeft, quad.TopRight, quad.BottomRight, quad.BottomLeft];
        for (var i = 0; i < points.Length; i++)
        {
            var px = (points[i].X - 12 + 55) * 0.55;
            var py = (points[i].Y - 21) * 0.55;
            AssertCorner(corners[i], 12 + px * cos - py * sin, 21 + px * sin + py * cos);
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

        AssertCorner(quad.TopLeft, 21, 40.5);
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
            ]);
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
            new LineSample([]) { LineOffsetX = 20, LineScale = 0.5 },
            dpiScale: 1);

        Point[] corners = [quad.TopLeft, quad.TopRight, quad.BottomRight, quad.BottomLeft];
        Assert.All(corners, corner =>
        {
            Assert.Equal(120, corner.X, 6);
            Assert.Equal(0, corner.Y, 6);
        });
    }

    [StaFact]
    public void FillZero_KeepsTheGlyphAtTheDimBaseOpacity()
    {
        var bitmap = CreateBitmap(4, 4, white: true);
        var compositor = new LineCompositor(16, 16);
        var pixels = new byte[16 * 16 * 4];

        compositor.Render(
            pixels,
            16 * 4,
            CreateGlyphPlan(bitmap),
            CreateGlyphSample(fill: 0),
            dpiScale: 1,
            surfaceOpacity: 1);

        // 45% of opaque white: premultiplied B/G/R/A land near 115.
        var index = (1 * 16 + 1) * 4;
        for (var channel = 0; channel < 4; channel++)
        {
            Assert.InRange(pixels[index + channel], (byte)113, (byte)116);
        }
    }

    [StaFact]
    public void FillOne_PaintsTheGlyphAtFullBrightness()
    {
        var bitmap = CreateBitmap(4, 4, white: true);
        var compositor = new LineCompositor(16, 16);
        var pixels = new byte[16 * 16 * 4];

        compositor.Render(
            pixels,
            16 * 4,
            CreateGlyphPlan(bitmap),
            CreateGlyphSample(fill: 1),
            dpiScale: 1,
            surfaceOpacity: 1);

        AssertPixel(pixels, 16, 1, 1, 255, 255, 255, 255);
    }

    [StaFact]
    public void FillHalf_WipesBrightLeftSide_KeepRightSideDim()
    {
        var bitmap = CreateBitmap(8, 1, white: true);
        var compositor = new LineCompositor(16, 4);
        var pixels = new byte[16 * 4 * 4];

        compositor.Render(
            pixels,
            16 * 4,
            CreateGlyphPlan(bitmap),
            CreateGlyphSample(fill: 0.5),
            dpiScale: 1,
            surfaceOpacity: 1);

        // uv 0.06 (left) sits clear of the feather band: bright.
        AssertPixel(pixels, 16, 0, 0, 255, 255, 255, 255);
        // uv 0.94 (right) is fully on the dim side.
        var dimIndex = (0 * 16 + 7) * 4;
        for (var channel = 0; channel < 4; channel++)
        {
            Assert.InRange(pixels[dimIndex + channel], (byte)113, (byte)116);
        }
    }

    [StaFact]
    public void FillHalf_RotatedQuad_WipesBrightAndDimRegions()
    {
        var bitmap = CreateBitmap(8, 1, white: true);
        var compositor = new LineCompositor(16, 4);
        var pixels = new byte[16 * 4 * 4];

        var frame = new GlyphFrame(1, 10, 0, 0, 1, true, false, 0.5);
        compositor.Render(
            pixels,
            16 * 4,
            CreateGlyphPlan(bitmap),
            new LineSample([frame]),
            dpiScale: 1,
            surfaceOpacity: 1);

        var bright = false;
        var dim = false;
        for (var i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] > 240)
            {
                bright = true;
            }
            else if (pixels[i] is > 100 and < 130)
            {
                dim = true;
            }
        }

        Assert.True(bright);
        Assert.True(dim);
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
        var sample = new LineSample([]) { TranslationOpacity = 1 };
        var compositor = new LineCompositor(32, 32);
        var pixels = new byte[32 * 32 * 4];

        compositor.Render(pixels, 32 * 4, plan, sample, dpiScale: 1, surfaceOpacity: 1);

        AssertPixel(pixels, 32, 10, 20, 255, 255, 255, 255);
        AssertPixel(pixels, 32, 13, 23, 255, 255, 255, 255);
        AssertPixel(pixels, 32, 9, 20, 0, 0, 0, 0);
    }

    [StaFact]
    public void GlitchNone_ProducesTheSamePixelsAsNoGlitch()
    {
        var bitmap = CreateBitmap(4, 4, white: true);
        var plan = CreateGlyphPlan(bitmap);
        var baseline = new LineCompositor(16, 16);
        var glitched = new LineCompositor(16, 16);
        var expected = new byte[16 * 16 * 4];
        var actual = new byte[16 * 16 * 4];

        baseline.Render(expected, 16 * 4, plan, CreateGlyphSample(), 1, 1);
        glitched.Render(actual, 16 * 4, plan, CreateGlitchSample(GlitchFrame.None), 1, 1);

        Assert.Equal(expected, actual);
    }

    [StaFact]
    public void LineShift_MovesTheWholeLine()
    {
        var bitmap = CreateBitmap(4, 4, white: true);
        var compositor = new LineCompositor(16, 16);
        var pixels = new byte[16 * 16 * 4];

        compositor.Render(
            pixels,
            16 * 4,
            CreateGlyphPlan(bitmap),
            CreateGlitchSample(new GlitchFrame(0, 0, 0, 2, 0, 1, 0)),
            dpiScale: 1,
            surfaceOpacity: 1);

        AssertPixel(pixels, 16, 0, 0, 0, 0, 0, 0);
        AssertPixel(pixels, 16, 2, 0, 255, 255, 255, 255);
        AssertPixel(pixels, 16, 5, 0, 255, 255, 255, 255);
        AssertPixel(pixels, 16, 6, 0, 0, 0, 0, 0);
    }

    [StaFact]
    public void RgbSplit_ShiftsChannelsAndKeepsPremultipliedAlpha()
    {
        var bitmap = CreateBitmap(4, 4, white: true);
        var compositor = new LineCompositor(16, 16);
        var pixels = new byte[16 * 16 * 4];

        compositor.Render(
            pixels,
            16 * 4,
            CreateGlyphPlan(bitmap),
            CreateGlitchSample(new GlitchFrame(2, 0, 0, 0, 0, 1, 0)),
            dpiScale: 1,
            surfaceOpacity: 1);

        AssertPixel(pixels, 16, 0, 0, 255, 255, 0, 255); // 青：蓝通道来自右侧
        AssertPixel(pixels, 16, 2, 0, 0, 255, 255, 255); // 黄：红通道来自左侧
        AssertPixel(pixels, 16, 5, 0, 0, 0, 255, 255);   // 红色毛边
        AssertPixel(pixels, 16, 6, 0, 0, 0, 0, 0);

        for (var i = 0; i < pixels.Length; i += 4)
        {
            Assert.True(pixels[i] <= pixels[i + 3]);
            Assert.True(pixels[i + 1] <= pixels[i + 3]);
            Assert.True(pixels[i + 2] <= pixels[i + 3]);
        }
    }

    [StaFact]
    public void Slice_ShiftsEveryBandHorizontally()
    {
        var bitmap = CreateBitmap(4, 24, white: true);
        var plan = CreateGlyphPlan(bitmap);
        var baseline = new LineCompositor(32, 32);
        var sliced = new LineCompositor(32, 32);
        var expected = new byte[32 * 32 * 4];
        var actual = new byte[32 * 32 * 4];

        baseline.Render(expected, 32 * 4, plan, CreateGlyphSample(), 1, 1);
        sliced.Render(
            actual,
            32 * 4,
            plan,
            CreateGlitchSample(new GlitchFrame(0, 4, 0, 0, 0, 1, 1234)),
            1,
            1);

        var changed = 0;
        for (var y = 0; y < 24; y++)
        {
            var shift = DetectRowShift(expected, actual, 32, y);
            Assert.NotNull(shift);
            Assert.True(shift is >= -4 and <= 4);
            if (shift != 0)
            {
                changed++;
            }
        }

        Assert.True(changed > 0);
    }

    [StaFact]
    public void Static_ClearsEveryPixelAtFullAmount()
    {
        var bitmap = CreateBitmap(4, 4, white: true);
        var compositor = new LineCompositor(16, 16);
        var pixels = new byte[16 * 16 * 4];

        compositor.Render(
            pixels,
            16 * 4,
            CreateGlyphPlan(bitmap),
            CreateGlitchSample(new GlitchFrame(0, 0, 1, 0, 0, 1, 99)),
            dpiScale: 1,
            surfaceOpacity: 1);

        Assert.All(pixels, value => Assert.Equal(0, value));
    }

    [StaFact]
    public void Scanlines_DarkenEveryThirdRowOnly()
    {
        var bitmap = CreateBitmap(4, 4, white: true);
        var compositor = new LineCompositor(16, 16);
        var pixels = new byte[16 * 16 * 4];

        compositor.Render(
            pixels,
            16 * 4,
            CreateGlyphPlan(bitmap),
            CreateGlitchSample(new GlitchFrame(0, 0, 0, 0, 1, 1, 0)),
            dpiScale: 1,
            surfaceOpacity: 1);

        AssertPixel(pixels, 16, 0, 0, 102, 102, 102, 102);
        AssertPixel(pixels, 16, 0, 1, 255, 255, 255, 255);
        AssertPixel(pixels, 16, 10, 10, 0, 0, 0, 0);
    }

    [StaFact]
    public void GlitchOpacity_IsAppliedToTheWholeLayer()
    {
        var bitmap = CreateBitmap(4, 4, white: true);
        var compositor = new LineCompositor(16, 16);
        var pixels = new byte[16 * 16 * 4];

        compositor.Render(
            pixels,
            16 * 4,
            CreateGlyphPlan(bitmap),
            CreateGlitchSample(new GlitchFrame(0, 0, 0, 0, 0, 0.5, 0)),
            dpiScale: 1,
            surfaceOpacity: 1);

        var index = (1 * 16 + 1) * 4;
        for (var channel = 0; channel < 4; channel++)
        {
            Assert.InRange(pixels[index + channel], (byte)127, (byte)128);
        }
    }

    [StaFact]
    public void GlitchPasses_KeepTransparentPixelsTransparent()
    {
        var bitmap = CreateBitmap(4, 4, white: true);
        var compositor = new LineCompositor(16, 16);
        var pixels = new byte[16 * 16 * 4];

        compositor.Render(
            pixels,
            16 * 4,
            CreateGlyphPlan(bitmap),
            CreateGlitchSample(new GlitchFrame(4, 4, 0.5, 0, 1, 1, 5)),
            dpiScale: 1,
            surfaceOpacity: 1);

        Assert.Equal(0, pixels[(15 * 16 + 15) * 4 + 3]);
    }

    private static LineSample CreateGlitchSample(GlitchFrame glitch)
    {
        var sample = CreateGlyphSample();
        sample.Glitch = glitch;
        return sample;
    }

    private static int? DetectRowShift(byte[] baseline, byte[] candidate, int width, int y)
    {
        for (var shift = -4; shift <= 4; shift++)
        {
            var matches = true;
            for (var x = 0; x < width && matches; x++)
            {
                var sourceX = x - shift;
                var expectedAlpha = sourceX >= 0 && sourceX < width
                    ? baseline[(y * width + sourceX) * 4 + 3]
                    : (byte)0;
                matches = candidate[(y * width + x) * 4 + 3] == expectedAlpha;
            }

            if (matches)
            {
                return shift;
            }
        }

        return null;
    }

    private static GlyphBitmap CreateBitmap(int width, int height, bool white)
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

        return new GlyphBitmap(pixels, width, height, width, height);
    }

    private static LineLayoutPlan CreateGlyphPlan(
        GlyphBitmap bitmap,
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

    private static LineSample CreateGlyphSample(double glyphOpacity = 1, double fill = 1) =>
        new(
            [new GlyphFrame(1, 0, 0, 0, glyphOpacity, true, false, fill)]);

    private static LineSample CreateLine() => new([]);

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
