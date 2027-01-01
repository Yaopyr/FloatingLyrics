using System.Windows;
using System.Windows.Media.Media3D;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Placement;

namespace FloatingLyrics.App.Tests.Overlay;

/// <summary>
/// Covers the window-free render surface: DIP-to-pixel sizing, the presenter's
/// frame buffer, forwarding to the presenter and idempotent disposal.
/// </summary>
public class LineRenderSurfaceTests
{
    [Fact]
    public void Constructor_ScalesContentDipToPixels()
    {
        var presenter = new FakeLayerPresenter(400 * 200 * 4);
        using var surface = new LineRenderSurface(new Size(200, 100), dpi: 2, presenter);

        Assert.Equal(400, surface.PixelWidth);
        Assert.Equal(200, surface.PixelHeight);
        Assert.Equal(400 * 200 * 4, surface.FrameBuffer.Length);
    }

    [Fact]
    public void Present_ForwardsBoundsAndOpacity()
    {
        var presenter = new FakeLayerPresenter(400 * 200 * 4);
        var bounds = new PixelRect(12, 34, 400, 200);
        using var surface = new LineRenderSurface(new Size(200, 100), dpi: 2, presenter);
        surface.PlaceAt(bounds);

        surface.Present(0.5, frameVersion: 0);

        var call = Assert.Single(presenter.Presents);
        Assert.Equal(bounds, call.Bounds);
        Assert.Equal(0.5, call.Opacity);
    }

    [Fact]
    public void NeedsPresent_TracksDirtyAndVersionChanges()
    {
        var presenter = new FakeLayerPresenter(400 * 200 * 4);
        using var surface = new LineRenderSurface(new Size(200, 100), dpi: 2, presenter);
        surface.PlaceAt(new PixelRect(12, 34, 400, 200));

        Assert.True(surface.NeedsPresent(frameVersion: 3));
        surface.Present(1, frameVersion: 3);
        Assert.False(surface.NeedsPresent(frameVersion: 3));
        Assert.True(surface.NeedsPresent(frameVersion: 4));

        surface.Show();
        Assert.True(surface.NeedsPresent(frameVersion: 3));
        surface.Present(1, frameVersion: 3);
        Assert.False(surface.NeedsPresent(frameVersion: 3));

        surface.Hide();
        Assert.True(surface.NeedsPresent(frameVersion: 3));
        surface.Present(1, frameVersion: 3);
        Assert.False(surface.NeedsPresent(frameVersion: 3));

        surface.PlaceAt(new PixelRect(5, 6, 400, 200));
        Assert.True(surface.NeedsPresent(frameVersion: 3));
    }

    [Fact]
    public void Invalidate_RequestsTheNextPresentWithoutTouchingTheFrameVersion()
    {
        var presenter = new FakeLayerPresenter(400 * 200 * 4);
        using var surface = new LineRenderSurface(new Size(200, 100), dpi: 2, presenter);
        surface.PlaceAt(new PixelRect(12, 34, 400, 200));
        surface.Present(1, frameVersion: 3);
        Assert.False(surface.NeedsPresent(frameVersion: 3));

        // Per-frame pose changes (mouse parallax) mark the pixels stale while
        // the timeline version stays untouched.
        surface.Invalidate();

        Assert.True(surface.NeedsPresent(frameVersion: 3));
        Assert.True(surface.Present(1, frameVersion: 3));
        Assert.False(surface.NeedsPresent(frameVersion: 3));
    }

    [Fact]
    public void Present_AlwaysCallsThePresenter()
    {
        // The skip decision lives in NeedsPresent. A called Present must upload
        // the active animation frame even when the version did not change.
        var presenter = new FakeLayerPresenter(400 * 200 * 4);
        using var surface = new LineRenderSurface(new Size(200, 100), dpi: 2, presenter);
        surface.PlaceAt(new PixelRect(12, 34, 400, 200));

        Assert.True(surface.Present(1, frameVersion: 5));
        Assert.False(surface.NeedsPresent(frameVersion: 5));
        Assert.True(surface.Present(1, frameVersion: 5));
        Assert.Equal(2, presenter.Presents.Count);
    }

    [Fact]
    public void ActiveAnimationFrame_IsPresentedEveryTick()
    {
        // Mirrors the frame-tick gate: while float runs, the timeline reports
        // HasActiveFrame every tick, so every composited frame must be uploaded
        // even though FrameVersion stays constant.
        var plan = CreatePlan(CreateWhiteBitmap(4, 4));
        var timeline = new LineAnimationTimeline(
            plan,
            CreateFloatAnimation(),
            motionAllowed: true,
            seed: 42);
        var presenter = new FakeLayerPresenter(8 * 8 * 4);
        using var surface = new LineRenderSurface(8, 8, presenter);
        surface.PlaceAt(new PixelRect(0, 0, 8, 8));

        const int ticks = 5;
        var now = TimeSpan.Zero;
        for (var i = 0; i < ticks; i++)
        {
            timeline.Sample(now, 0.016);
            Assert.True(timeline.HasActiveFrame);
            if (i > 0)
            {
                // The gate is closed after the first upload, yet the active
                // frame still has to reach the screen.
                Assert.False(surface.NeedsPresent(timeline.FrameVersion));
            }

            surface.Present(1, timeline.FrameVersion);
            now += TimeSpan.FromMilliseconds(16);
        }

        Assert.Equal(ticks, presenter.Presents.Count);
    }

    [Fact]
    public void BringToTop_ForwardsToPresenterOnce()
    {
        var presenter = new FakeLayerPresenter();
        using var surface = new LineRenderSurface(new Size(10, 10), dpi: 1, presenter);

        surface.BringToTop();

        Assert.Equal(1, presenter.BringToTopCount);
    }

    [Fact]
    public void BringToTop_AfterDispose_DoesNotForward()
    {
        var presenter = new FakeLayerPresenter();
        var surface = new LineRenderSurface(new Size(10, 10), dpi: 1, presenter);

        surface.Dispose();
        surface.BringToTop();

        Assert.Equal(0, presenter.BringToTopCount);
    }

    [Fact]
    public void Dispose_DisposesThePresenterOnce()
    {
        var presenter = new FakeLayerPresenter();
        var surface = new LineRenderSurface(new Size(10, 10), dpi: 1, presenter);

        surface.Dispose();
        surface.Dispose();

        Assert.Equal(1, presenter.DisposeCount);
    }

    [Fact]
    public void OffsetQuad_LandsAtTheGivenPixelOffset()
    {
        var bitmap = CreateWhiteBitmap(4, 4);
        var plan = CreatePlan(bitmap);
        var sample = new LineSample([new GlyphFrame(1, 0, 0, 0, 1, true)]);
        var compositor = new LineCompositor(32, 32);
        var pixels = new byte[32 * 32 * 4];

        compositor.Render(
            pixels,
            32 * 4,
            plan,
            sample,
            dpiScale: 1,
            surfaceOpacity: 1,
            offsetX: 10,
            offsetY: 20);

        Assert.Equal(255, pixels[(20 * 32 + 10) * 4 + 3]);
        Assert.Equal(255, pixels[(23 * 32 + 13) * 4 + 3]);
        Assert.Equal(0, pixels[(20 * 32 + 9) * 4 + 3]);
        Assert.Equal(0, pixels[(19 * 32 + 10) * 4 + 3]);
    }

    [Fact]
    public void LayerFade_IsCarriedByThePresenterNotTheCompositor()
    {
        // The integration path neutralizes the sample layer opacity before
        // compositing, so the exit fade is applied exactly once, by the
        // presenter. Feeding the faded sample to the compositor would square it.
        var bitmap = CreateWhiteBitmap(4, 4);
        var plan = CreatePlan(bitmap);
        var sample = new LineSample([new GlyphFrame(1, 0, 0, 0, 1, true)]) { Opacity = 0.5 };
        var compositor = new LineCompositor(8, 8);
        var presenter = new FakeLayerPresenter(8 * 8 * 4);
        using var surface = new LineRenderSurface(8, 8, presenter);

        compositor.Render(
            surface.FrameBuffer,
            8 * 4,
            plan,
            new LineSample(sample.Glyphs) { Opacity = 1 },
            dpiScale: 1,
            surfaceOpacity: 1);
        surface.Present(sample.Opacity, frameVersion: 0);

        Assert.Equal(255, surface.FrameBuffer[3]);
        Assert.Equal(0.5, Assert.Single(presenter.Presents).Opacity);
    }

    private static LineLayoutPlan CreatePlan(GlyphBitmap bitmap) =>
        new(
            [new GlyphPlacement(0, bitmap, 0, 0, 0)],
            null,
            0,
            0,
            0,
            bitmap.Width,
            bitmap.Height,
            bitmap.Width,
            bitmap.Height,
            0,
            0,
            1,
            Matrix3D.Identity,
            new Size(bitmap.Width, bitmap.Height));

    private static AnimationSettings CreateFloatAnimation() => new(
        Elastic: true,
        Rotate: false,
        FlyIn: false,
        Speed: 1,
        JitterPixels: 0,
        JitterDegrees: 0,
        FadeOutMs: 600,
        Perspective3D: false,
        PerspectiveYawMax: 0,
        PerspectivePitchMax: 0,
        PerspectiveRollMax: 0,
        PerspectiveStrength: 0,
        FloatAmplitude: 10,
        FloatSpeed: 1,
        ShakeAmplitude: 0,
        Mode: MotionMode.WholeLine,
        Exit: ExitEffect.Fade,
        GlitchBurstEffects: [],
        GlitchPersistentEffects: [],
        GlitchIntensity: 0.5,
        GlitchIntervalSeconds: 7);

    private static GlyphBitmap CreateWhiteBitmap(int width, int height)
    {
        var stride = width * 4;
        var pixels = new byte[stride * height];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            // Pbgra32 opaque white: B, G, R, A.
            pixels[i] = 255;
            pixels[i + 1] = 255;
            pixels[i + 2] = 255;
            pixels[i + 3] = 255;
        }

        return new GlyphBitmap(pixels, width, height, width, height);
    }

    private sealed class FakeLayerPresenter : ILayerPresenter
    {
        private readonly byte[] _buffer;

        public FakeLayerPresenter(int byteCount = 32 * 32 * 4)
        {
            _buffer = new byte[byteCount];
        }

        public List<(PixelRect Bounds, double Opacity)> Presents { get; } = [];

        public Span<byte> FrameBuffer => _buffer;

        public int DisposeCount { get; private set; }

        public int BringToTopCount { get; private set; }

        public void Present(PixelRect bounds, double opacity) => Presents.Add((bounds, opacity));

        public void BringToTop() => BringToTopCount++;

        public void Show()
        {
        }

        public void Hide()
        {
        }

        public void Dispose() => DisposeCount++;
    }
}
