using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Materials;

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
    public void PerFrameMatrixOverride_ReplacesThePlanMatrix()
    {
        var bitmap = CreateBitmap(4, 4, white: true);
        var compositor = new LineCompositor(16, 16);
        var pixels = new byte[16 * 16 * 4];
        var shifted = Matrix3D.Identity;
        shifted.Translate(new Vector3D(6, 2, 0));

        compositor.Render(
            pixels,
            16 * 4,
            CreateGlyphPlan(bitmap),
            CreateGlyphSample(),
            dpiScale: 1,
            surfaceOpacity: 1,
            planeToWindowOverride: shifted);

        // The quad follows the override matrix instead of the plan's identity.
        AssertPixel(pixels, 16, 0, 0, 0, 0, 0, 0);
        AssertPixel(pixels, 16, 5, 2, 0, 0, 0, 0);
        AssertPixel(pixels, 16, 6, 2, 255, 255, 255, 255);
        AssertPixel(pixels, 16, 9, 5, 255, 255, 255, 255);
        AssertPixel(pixels, 16, 10, 5, 0, 0, 0, 0);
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

    // ---- Glass software layers (ADR-0014, ticket #44) ----

    [StaFact]
    public void RenderGlass_OverlayMatchesTheNormalRenderOfTheShellOverlay()
    {
        var fixture = CreateGlassFixture(["A", "B"], translation: "t");
        var compositor = new LineCompositor(fixture.Width, fixture.Height);
        var overlay = new byte[fixture.Width * fixture.Height * 4];
        var mask = new byte[fixture.Width * fixture.Height * 4];
        var expected = new byte[fixture.Width * fixture.Height * 4];
        var sample = CreateGlassSample(2, opacity: 1);

        // A glass plan carries the shell as its overlay bitmap, so the normal
        // single-layer render of that plan must equal the overlay layer.
        compositor.Render(
            expected,
            fixture.Width * 4,
            fixture.GlassPlan,
            sample,
            dpiScale: 1,
            surfaceOpacity: 1,
            offsetX: 3,
            offsetY: 5);
        compositor.RenderGlass(
            mask,
            fixture.Width * 4,
            overlay,
            fixture.Width * 4,
            fixture.GlassPlan,
            sample,
            dpiScale: 1,
            surfaceOpacity: 1,
            offsetX: 3,
            offsetY: 5);

        Assert.Contains(overlay, value => value != 0);
        Assert.Contains(mask, value => value != 0);
        Assert.Equal(expected, overlay);

        // The same holds once the screen-space glitch passes and the line
        // fade run: both layers take the identical post-processing path.
        var glitched = new LineSample(sample.Glyphs)
        {
            Opacity = 0.8,
            TranslationOpacity = sample.TranslationOpacity,
            Glitch = new GlitchFrame(3, 5, 0.2, 4, 0.8, 0.9, 77),
        };
        var expectedGlitch = new byte[fixture.Width * fixture.Height * 4];
        compositor.Render(
            expectedGlitch,
            fixture.Width * 4,
            fixture.GlassPlan,
            glitched,
            dpiScale: 1,
            surfaceOpacity: 0.7,
            offsetX: 3,
            offsetY: 5);
        compositor.RenderGlass(
            mask,
            fixture.Width * 4,
            overlay,
            fixture.Width * 4,
            fixture.GlassPlan,
            glitched,
            dpiScale: 1,
            surfaceOpacity: 0.7,
            offsetX: 3,
            offsetY: 5);

        Assert.Equal(expectedGlitch, overlay);
        AssertPremultiplied(overlay, fixture.Width, fixture.Height);
        AssertPremultiplied(mask, fixture.Width, fixture.Height);
    }

    [StaFact]
    public void RenderGlass_FillMaskMatchesTheNormalRenderOfTheMaskSprites()
    {
        var fixture = CreateGlassFixture(["A", "B"], translation: "t");
        var compositor = new LineCompositor(fixture.Width, fixture.Height);
        var mask = new byte[fixture.Width * fixture.Height * 4];
        var overlay = new byte[fixture.Width * fixture.Height * 4];
        var expectedMask = new byte[fixture.Width * fixture.Height * 4];

        // Every sample type the render path supports: rest, per-unit pop
        // transforms, line offset/rotation/scale, a 3D pose override, glitch
        // passes, the exit scatter frame and the fades.
        var samples = new (string Name, LineSample Sample, Matrix3D? Override, double Dpi, double SurfaceOpacity)[]
        {
            ("rest", CreateGlassSample(2, opacity: 1, translation: 1), null, 1, 1),
            ("pop", CreateGlassSample(2, opacity: 0.8, translation: 0.9, scale: 0.7, rotation: 18, offsetX: 9, offsetY: -6), null, 1, 1),
            ("line-transform", CreateGlassLine(2, lineOffsetX: 6, lineOffsetY: -3, lineRotation: 8, lineScale: 0.85), null, 1, 1),
            ("dpi", CreateGlassSample(2, opacity: 1, translation: 1, scale: 1.1, rotation: -6), null, 1.5, 1),
            ("3d-pose", CreateGlassSample(2, opacity: 1, translation: 1), CreatePerspectiveOverride(), 1, 1),
            ("glitch", CreateGlassGlitch(2, new GlitchFrame(3, 5, 0.25, 4, 0.8, 0.9, 77)), null, 1, 0.7),
            ("fade", CreateGlassSample(2, opacity: 0.35, translation: 0.2), null, 1, 0.6),
            ("exit", CreateGlassExit(2), null, 1, 1),
            ("zero-opacity", CreateGlassSample(2, opacity: 0), null, 1, 1),
        };

        foreach (var (name, sample, poseOverride, dpi, surfaceOpacity) in samples)
        {
            compositor.Render(
                expectedMask,
                fixture.Width * 4,
                fixture.MaskPlan,
                sample,
                dpiScale: dpi,
                surfaceOpacity: surfaceOpacity,
                offsetX: 2,
                offsetY: 3,
                planeToWindowOverride: poseOverride);
            compositor.RenderGlass(
                mask,
                fixture.Width * 4,
                overlay,
                fixture.Width * 4,
                fixture.GlassPlan,
                sample,
                dpiScale: dpi,
                surfaceOpacity: surfaceOpacity,
                offsetX: 2,
                offsetY: 3,
                planeToWindowOverride: poseOverride);

            // The mask layer is exactly the normal render of the mask sprites
            // (alpha channel), and stays pure white premultiplied.
            for (var index = 0; index < mask.Length; index += 4)
            {
                Assert.True(expectedMask[index + 3] == mask[index + 3], $"{name}: mask alpha differs at pixel {index / 4}.");
                Assert.True(mask[index] == mask[index + 3] && mask[index + 1] == mask[index + 3] && mask[index + 2] == mask[index + 3], $"{name}: mask pixel {index / 4} is not white premultiplied.");
            }

            AssertPremultiplied(overlay, fixture.Width, fixture.Height);
            AssertPremultiplied(mask, fixture.Width, fixture.Height);

            if (name == "zero-opacity")
            {
                Assert.All(mask, value => Assert.Equal(0, value));
                Assert.All(overlay, value => Assert.Equal(0, value));
            }
            else
            {
                Assert.Contains(mask, value => value != 0);
                Assert.Contains(overlay, value => value != 0);
            }
        }
    }

    [StaFact]
    public void RenderGlass_MaskAndOverlayStayRegisteredUnderTransforms()
    {
        var fixture = CreateGlassFixture(["A", "B"], translation: "t");
        var compositor = new LineCompositor(fixture.Width, fixture.Height);
        var mask = new byte[fixture.Width * fixture.Height * 4];
        var overlay = new byte[fixture.Width * fixture.Height * 4];

        var cases = new (string Name, LineSample Sample, Matrix3D? Override)[]
        {
            ("rest", CreateGlassSample(2, opacity: 1, translation: 1), null),
            ("pop", CreateGlassSample(2, opacity: 0.75, translation: 0.8, scale: 0.65, rotation: 18, offsetX: 9, offsetY: -6), null),
            ("3d-pose", CreateGlassSample(2, opacity: 1, translation: 1), CreatePerspectiveOverride()),
            ("fade", CreateGlassSample(2, opacity: 0.4, translation: 0.3, scale: 1.2, rotation: -12), null),
            ("exit-scatter", CreateGlassExit(2), null),
            ("glitch", CreateGlassGlitch(2, new GlitchFrame(4, 6, 0.2, 3, 0.8, 0.9, 4242)), null),
        };

        foreach (var (name, sample, poseOverride) in cases)
        {
            compositor.RenderGlass(
                mask,
                fixture.Width * 4,
                overlay,
                fixture.Width * 4,
                fixture.GlassPlan,
                sample,
                dpiScale: 1,
                surfaceOpacity: 0.9,
                offsetX: 2,
                offsetY: 3,
                planeToWindowOverride: poseOverride);

            var maskStats = MeasureAlpha(mask, fixture.Width, fixture.Height);
            var overlayStats = MeasureAlpha(overlay, fixture.Width, fixture.Height);
            Assert.True(maskStats.Count > 0, $"{name}: the mask layer is empty.");
            Assert.True(overlayStats.Count > 0, $"{name}: the overlay layer is empty.");

            // Every fill pixel sits under the overlay (tint / highlight reach
            // the same pixels) and the overlay's bounds enclose the mask's
            // (outer stroke and glow extend past the fill).
            for (var index = 0; index < mask.Length; index += 4)
            {
                if (mask[index + 3] > 0)
                {
                    Assert.True(overlay[index + 3] > 0, $"{name}: mask pixel {index / 4} has no overlay above it.");
                }
            }

            Assert.True(overlayStats.Left <= maskStats.Left && overlayStats.Top <= maskStats.Top, $"{name}: overlay bounds do not enclose the mask top-left.");
            Assert.True(overlayStats.Right >= maskStats.Right && overlayStats.Bottom >= maskStats.Bottom, $"{name}: overlay bounds do not enclose the mask bottom-right.");

            // Centroids stay registered: the glow is symmetric, so the
            // alpha-weighted centroids may differ only by a fraction of a pixel.
            Assert.InRange(Math.Abs(maskStats.CentroidX - overlayStats.CentroidX), 0, 2.0);
            Assert.InRange(Math.Abs(maskStats.CentroidY - overlayStats.CentroidY), 0, 2.0);
        }
    }

    [StaFact]
    public void RenderGlass_MaskAndOverlayFadeTogetherToEmpty()
    {
        var fixture = CreateGlassFixture(["A"], translation: null);
        var compositor = new LineCompositor(fixture.Width, fixture.Height);
        var mask = new byte[fixture.Width * fixture.Height * 4];
        var overlay = new byte[fixture.Width * fixture.Height * 4];
        var fullMask = new byte[fixture.Width * fixture.Height * 4];
        var fullOverlay = new byte[fixture.Width * fixture.Height * 4];

        compositor.RenderGlass(fullMask, fixture.Width * 4, fullOverlay, fixture.Width * 4, fixture.GlassPlan, CreateGlassSample(1, opacity: 1), 1, 1);

        Assert.Contains(fullMask, value => value != 0);
        Assert.Contains(fullOverlay, value => value != 0);
        foreach (var opacity in new[] { 0.5, 0.25 })
        {
            compositor.RenderGlass(mask, fixture.Width * 4, overlay, fixture.Width * 4, fixture.GlassPlan, CreateGlassSample(1, opacity: 1), 1, opacity);
            for (var index = 0; index < fullMask.Length; index += 4)
            {
                // Both layers dim by the same layer fade (1-level rounding).
                Assert.InRange((int)mask[index + 3], fullMask[index + 3] * opacity - 1, fullMask[index + 3] * opacity + 1);
                Assert.InRange((int)overlay[index + 3], fullOverlay[index + 3] * opacity - 1, fullOverlay[index + 3] * opacity + 1);
            }
        }

        // Zero surface opacity and a zero exit fade both empty the layers.
        compositor.RenderGlass(mask, fixture.Width * 4, overlay, fixture.Width * 4, fixture.GlassPlan, CreateGlassSample(1, opacity: 1), 1, 0);
        EmptyAlpha(mask);
        EmptyAlpha(overlay);
        compositor.RenderGlass(mask, fixture.Width * 4, overlay, fixture.Width * 4, fixture.GlassPlan, CreateGlassSample(1, opacity: 0), 1, 1);
        EmptyAlpha(mask);
        EmptyAlpha(overlay);
    }

    [StaFact]
    public void RenderGlass_SlicesAndNoise_TouchMaskAndOverlayIdentically()
    {
        var fixture = CreateGlassFixture(["A", "B"], translation: null);
        var compositor = new LineCompositor(fixture.Width, fixture.Height);
        var baselineMask = new byte[fixture.Width * fixture.Height * 4];
        var baselineOverlay = new byte[fixture.Width * fixture.Height * 4];
        var mask = new byte[fixture.Width * fixture.Height * 4];
        var overlay = new byte[fixture.Width * fixture.Height * 4];
        var sample = CreateGlassSample(2, opacity: 1);

        compositor.RenderGlass(baselineMask, fixture.Width * 4, baselineOverlay, fixture.Width * 4, fixture.GlassPlan, sample, 1, 1);

        // Slice bands: every row moves by the same horizontal offset in both
        // layers, so the mask stays registered with the overlay.
        var sliced = CreateGlassGlitch(2, new GlitchFrame(0, 4, 0, 0, 0, 1, 1234));
        compositor.RenderGlass(mask, fixture.Width * 4, overlay, fixture.Width * 4, fixture.GlassPlan, sliced, 1, 1);
        var shiftedRows = 0;
        for (var y = 0; y < fixture.Height; y++)
        {
            var rowHasMask = false;
            for (var x = 0; x < fixture.Width; x++)
            {
                if (baselineMask[(y * fixture.Width + x) * 4 + 3] != 0)
                {
                    rowHasMask = true;
                    break;
                }
            }

            if (!rowHasMask)
            {
                // A row outside the fill stays empty in both layers.
                for (var x = 0; x < fixture.Width; x++)
                {
                    Assert.Equal(0, mask[(y * fixture.Width + x) * 4 + 3]);
                }

                continue;
            }

            var overlayShift = DetectRowShift(baselineOverlay, overlay, fixture.Width, y);
            var maskShift = DetectRowShift(baselineMask, mask, fixture.Width, y);
            Assert.NotNull(overlayShift);
            Assert.NotNull(maskShift);
            Assert.Equal(overlayShift, maskShift);
            shiftedRows++;
        }

        Assert.True(shiftedRows > 0, "Expected rows inside the glyph fill.");

        // Noise clears the very same pixels in both layers.
        var noisy = CreateGlassGlitch(2, new GlitchFrame(0, 0, 0.5, 0, 0, 1, 99));
        compositor.RenderGlass(mask, fixture.Width * 4, overlay, fixture.Width * 4, fixture.GlassPlan, noisy, 1, 1);
        for (var index = 0; index < mask.Length; index += 4)
        {
            var maskCleared = baselineMask[index + 3] > 0 && mask[index + 3] == 0;
            var overlayCleared = baselineOverlay[index + 3] > 0 && overlay[index + 3] == 0;
            if (maskCleared)
            {
                Assert.True(overlay[index + 3] == 0, $"Noise cleared mask pixel {index / 4} but not its overlay.");
            }

            if (overlayCleared)
            {
                Assert.True(mask[index + 3] == 0, $"Noise cleared overlay pixel {index / 4} but not its mask.");
            }
        }

        var stillVisible = mask.Where((value, index) => index % 4 == 3 && value != 0).Any();
        var maskClearedCount = Enumerable.Range(0, mask.Length / 4).Count(index => mask[index * 4 + 3] == 0 && baselineMask[index * 4 + 3] > 0);
        Assert.True(maskClearedCount > 0, "Expected the static to clear some mask pixels.");
        Assert.True(stillVisible, "Expected the static to leave some mask pixels visible.");
    }

    [StaFact]
    public void RenderGlass_ChromaticSplitKeepsTheMaskWhiteAndRegistered()
    {
        var fixture = CreateGlassFixture(["A", "B"], translation: null);
        var compositor = new LineCompositor(fixture.Width, fixture.Height);
        var mask = new byte[fixture.Width * fixture.Height * 4];
        var overlay = new byte[fixture.Width * fixture.Height * 4];
        var sample = CreateGlassGlitch(2, new GlitchFrame(4, 0, 0, 0, 0, 1, 0));

        compositor.RenderGlass(mask, fixture.Width * 4, overlay, fixture.Width * 4, fixture.GlassPlan, sample, 1, 1);

        var maskStats = MeasureAlpha(mask, fixture.Width, fixture.Height);
        var overlayStats = MeasureAlpha(overlay, fixture.Width, fixture.Height);
        Assert.True(maskStats.Count > 0);
        for (var index = 0; index < mask.Length; index += 4)
        {
            // The mask stays white premultiplied even after the colour split.
            Assert.Equal(mask[index + 3], mask[index]);
            Assert.Equal(mask[index + 3], mask[index + 1]);
            Assert.Equal(mask[index + 3], mask[index + 2]);
        }

        Assert.True(overlayStats.Left <= maskStats.Left && overlayStats.Right >= maskStats.Right, "The split overlay must still enclose the split mask.");
        Assert.InRange(Math.Abs(maskStats.CentroidX - overlayStats.CentroidX), 0, 2.0);
        Assert.InRange(Math.Abs(maskStats.CentroidY - overlayStats.CentroidY), 0, 2.0);
        AssertPremultiplied(overlay, fixture.Width, fixture.Height);
        AssertPremultiplied(mask, fixture.Width, fixture.Height);
    }

    [StaFact]
    public void RenderGlass_OverlayInteriorNeverContainsAnOpaqueFill()
    {
        var fixture = CreateGlassFixture(["A"], outline: 0, glow: 0, material: GlyphMaterial.Frosted, strength: 1.0);
        var compositor = new LineCompositor(fixture.Width, fixture.Height);
        var mask = new byte[fixture.Width * fixture.Height * 4];
        var overlay = new byte[fixture.Width * fixture.Height * 4];
        compositor.RenderGlass(mask, fixture.Width * 4, overlay, fixture.Width * 4, fixture.GlassPlan, CreateGlassSample(1, opacity: 1), 1, 1);

        var interior = 0;
        var maxOverlayAlpha = 0;
        for (var index = 0; index < mask.Length; index += 4)
        {
            if (mask[index + 3] < 250)
            {
                continue;
            }

            interior++;
            maxOverlayAlpha = Math.Max(maxOverlayAlpha, overlay[index + 3]);
        }

        Assert.True(interior > 100, "Expected fully covered fill pixels.");
        Assert.True(maxOverlayAlpha <= 160, $"The overlay interior alpha reached {maxOverlayAlpha}; it must stay a translucent tint/highlight only.");
        Assert.True(maxOverlayAlpha > 20, "Expected a visible tint in the overlay interior.");
    }

    [StaFact]
    public void RenderGlass_RejectsPlansWithoutGlassLayersAndBadBuffers()
    {
        var bitmap = CreateBitmap(4, 4, white: true);
        var standardPlan = CreateGlyphPlan(bitmap);
        var compositor = new LineCompositor(16, 16);
        var buffer = new byte[16 * 16 * 4];
        var other = new byte[16 * 16 * 4];

        Assert.Throws<ArgumentException>(() =>
            compositor.RenderGlass(buffer, 16 * 4, other, 16 * 4, standardPlan, CreateGlyphSample(), 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            compositor.RenderGlass(buffer, 16 * 4 - 1, other, 16 * 4, standardPlan, CreateGlyphSample(), 1, 1));
        Assert.Throws<ArgumentException>(() =>
            compositor.RenderGlass(buffer.AsSpan(0, 100), 16 * 4, other, 16 * 4, standardPlan, CreateGlyphSample(), 1, 1));
    }

    private static GlyphStyle GlassStyle(
        Color? color = null,
        double fontSize = 64,
        double dpi = 1,
        double outline = 2,
        double glow = 0.7,
        GlyphMaterial material = GlyphMaterial.Acrylic,
        double strength = 0.7)
    {
        var style = new GlyphStyle(
            "Segoe UI",
            fontSize,
            FontWeights.Normal,
            color ?? Color.FromRgb(0x2E, 0x86, 0xC1),
            Colors.Black,
            outline,
            glow,
            dpi);
        var resolution = GlyphMaterialPolicy.Resolve(material, strength, GlyphMaterialCapabilities.GlassReady);
        return style with
        {
            Material = resolution.Material,
            MaterialStrength = resolution.Strength,
            RenderMode = resolution.RenderMode,
            Recipe = resolution.Recipe,
        };
    }

    private sealed record GlassFixture(
        LineLayoutPlan GlassPlan,
        LineLayoutPlan MaskPlan,
        int Width,
        int Height,
        int GlyphCount,
        bool HasTranslation);

    private static GlassFixture CreateGlassFixture(
        string[] units,
        string? translation = null,
        double outline = 2,
        double glow = 0.7,
        GlyphMaterial material = GlyphMaterial.Acrylic,
        double strength = 0.7)
    {
        var cache = new GlyphBitmapCache();
        Color[] palette =
        [
            Color.FromRgb(0x2E, 0x86, 0xC1),
            Color.FromRgb(0xD9, 0x5A, 0x3C),
        ];
        const double left = 4;
        const double top = 6;
        var placements = new List<GlyphPlacement>();
        var maskPlacements = new List<GlyphPlacement>();
        var x = left;
        var maxHeight = 0.0;
        for (var i = 0; i < units.Length; i++)
        {
            var style = GlassStyle(palette[i % palette.Length], outline: outline, glow: glow, material: material, strength: strength);
            var shell = cache.Get(units[i], style, GlyphBitmapLayer.Shell);
            var mask = cache.Get(units[i], style, GlyphBitmapLayer.FillMask);
            Assert.Equal(shell.PixelWidth, mask.PixelWidth);
            Assert.Equal(shell.PixelHeight, mask.PixelHeight);
            placements.Add(new GlyphPlacement(i, shell, x, top, 0, mask));
            maskPlacements.Add(new GlyphPlacement(i, mask, x, top, 0));
            x += shell.Width + 2;
            maxHeight = Math.Max(maxHeight, shell.Height);
        }

        GlyphBitmap? translationShell = null;
        GlyphBitmap? translationMask = null;
        double translationTop = top + maxHeight + 4;
        if (translation is not null)
        {
            var style = GlassStyle(palette[0], fontSize: 32, outline: 1, glow: 0.4, material: material, strength: strength);
            translationShell = cache.Get(translation, style, GlyphBitmapLayer.Shell);
            translationMask = cache.Get(translation, style, GlyphBitmapLayer.FillMask);
        }

        var width = (int)Math.Ceiling(Math.Max(x, translationShell is not null ? left + translationShell.Width : 0) + left) + 2;
        var height = (int)Math.Ceiling(translationTop + (translationShell?.Height ?? 0) + top) + 2;

        LineLayoutPlan Build(bool mask)
        {
            var glyphs = mask ? maskPlacements : placements;
            return new LineLayoutPlan(
                glyphs,
                mask ? translationMask : translationShell,
                left,
                translationTop,
                translationShell is not null ? 0.85 : 0,
                width,
                height,
                width,
                height,
                0,
                0,
                1,
                Matrix3D.Identity,
                new Size(width, height),
                TranslationMask: mask ? null : translationMask);
        }

        return new GlassFixture(Build(false), Build(true), width, height, units.Length, translationShell is not null);
    }

    private static LineSample CreateGlassSample(
        int glyphCount,
        double opacity,
        double translation = 0,
        double scale = 1,
        double rotation = 0,
        double offsetX = 0,
        double offsetY = 0)
    {
        var frames = new GlyphFrame[glyphCount];
        for (var i = 0; i < glyphCount; i++)
        {
            frames[i] = new GlyphFrame(scale, rotation + i * 3, offsetX + i * 5, offsetY - i * 4, opacity - i * 0.1, true);
        }

        return new LineSample(frames) { TranslationOpacity = translation };
    }

    private static LineSample CreateGlassLine(int glyphCount, double lineOffsetX, double lineOffsetY, double lineRotation, double lineScale)
    {
        var sample = CreateGlassSample(glyphCount, opacity: 1, translation: 1);
        sample.LineOffsetX = lineOffsetX;
        sample.LineOffsetY = lineOffsetY;
        sample.LineRotation = lineRotation;
        sample.LineScale = lineScale;
        return sample;
    }

    private static LineSample CreateGlassGlitch(int glyphCount, GlitchFrame glitch)
    {
        var sample = CreateGlassSample(glyphCount, opacity: 1);
        sample.Glitch = glitch;
        return sample;
    }

    private static LineSample CreateGlassExit(int glyphCount)
    {
        // Exit scatter/reverse: the offset is applied before scale and rotation
        // and the per-glyph fade dims the layer; the glitch exit adds a shift
        // and slices like the real exit timeline does.
        var frames = new GlyphFrame[glyphCount];
        for (var i = 0; i < glyphCount; i++)
        {
            frames[i] = new GlyphFrame(0.55 - i * 0.05, 12 + i * 5, 30 - i * 14, -18 + i * 9, 0.6 - i * 0.15, true, TransformOffset: true);
        }

        return new LineSample(frames)
        {
            Opacity = 0.8,
            Glitch = new GlitchFrame(2, 4, 0.1, 3, 0.5, 0.85, 31),
        };
    }

    private static Matrix3D CreatePerspectiveOverride()
    {
        // A yaw/pitch/roll-like pose with a perspective term so the quad is no
        // longer axis aligned and the projection divides by W.
        var matrix = Matrix3D.Identity;
        matrix.Rotate(new Quaternion(new Vector3D(0, 1, 0), 24));
        matrix.Rotate(new Quaternion(new Vector3D(1, 0, 0), -12));
        matrix.Scale(new Vector3D(0.9, 0.9, 1));
        matrix.Translate(new Vector3D(5, -4, 0));
        matrix.M14 = 0.0008;
        matrix.M24 = 0.0004;
        return matrix;
    }

    private static void EmptyAlpha(byte[] pixels) => Assert.All(pixels, value => Assert.Equal(0, value));

    private static void AssertPremultiplied(byte[] pixels, int width, int height)
    {
        Assert.Equal(width * height * 4, pixels.Length);
        for (var index = 0; index < pixels.Length; index += 4)
        {
            var alpha = pixels[index + 3];
            Assert.True(
                pixels[index] <= alpha && pixels[index + 1] <= alpha && pixels[index + 2] <= alpha,
                $"Pixel {index / 4} is not premultiplied: B={pixels[index]} G={pixels[index + 1]} R={pixels[index + 2]} A={alpha}");
        }
    }

    private readonly record struct AlphaStats(
        int Count,
        double CentroidX,
        double CentroidY,
        int Left,
        int Top,
        int Right,
        int Bottom);

    private static AlphaStats MeasureAlpha(byte[] pixels, int width, int height)
    {
        var count = 0;
        double sum = 0;
        double weightedX = 0;
        double weightedY = 0;
        var left = int.MaxValue;
        var top = int.MaxValue;
        var right = int.MinValue;
        var bottom = int.MinValue;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var alpha = pixels[(y * width + x) * 4 + 3];
                if (alpha == 0)
                {
                    continue;
                }

                count++;
                sum += alpha;
                weightedX += alpha * x;
                weightedY += alpha * y;
                left = Math.Min(left, x);
                top = Math.Min(top, y);
                right = Math.Max(right, x);
                bottom = Math.Max(bottom, y);
            }
        }

        return count == 0
            ? new AlphaStats(0, 0, 0, 0, 0, 0, 0)
            : new AlphaStats(count, weightedX / sum, weightedY / sum, left, top, right, bottom);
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

    private static LineSample CreateGlyphSample(double glyphOpacity = 1) =>
        new(
            [new GlyphFrame(1, 0, 0, 0, glyphOpacity, true)]);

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
