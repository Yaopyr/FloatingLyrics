using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using FloatingLyrics.App.Overlay.Rendering;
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
    public void Present_SkipsWhenVersionIsUnchangedAndNothingIsDirty()
    {
        var presenter = new FakeLayerPresenter(400 * 200 * 4);
        using var surface = new LineRenderSurface(new Size(200, 100), dpi: 2, presenter);
        surface.PlaceAt(new PixelRect(12, 34, 400, 200));

        Assert.True(surface.NeedsPresent(frameVersion: 3));
        Assert.True(surface.Present(1, frameVersion: 3));
        Assert.False(surface.NeedsPresent(frameVersion: 3));
        Assert.False(surface.Present(1, frameVersion: 3));
        Assert.Single(presenter.Presents);
    }

    [Fact]
    public void Present_AfterPlaceAt_PresentsAgain()
    {
        var presenter = new FakeLayerPresenter(400 * 200 * 4);
        using var surface = new LineRenderSurface(new Size(200, 100), dpi: 2, presenter);
        surface.PlaceAt(new PixelRect(12, 34, 400, 200));

        Assert.True(surface.Present(1, frameVersion: 1));
        Assert.False(surface.Present(1, frameVersion: 1));

        surface.PlaceAt(new PixelRect(5, 6, 400, 200));

        Assert.True(surface.NeedsPresent(frameVersion: 1));
        Assert.True(surface.Present(1, frameVersion: 1));
        Assert.Equal(2, presenter.Presents.Count);
    }

    [Fact]
    public void Present_ForceAlwaysPresents()
    {
        var presenter = new FakeLayerPresenter(400 * 200 * 4);
        using var surface = new LineRenderSurface(new Size(200, 100), dpi: 2, presenter);
        surface.PlaceAt(new PixelRect(12, 34, 400, 200));

        Assert.True(surface.Present(1, frameVersion: 5));
        Assert.True(surface.Present(1, frameVersion: 5, force: true));
        Assert.Equal(2, presenter.Presents.Count);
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

    private static LineLayoutPlan CreatePlan(BitmapSource bitmap) =>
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

    private static BitmapSource CreateWhiteBitmap(int width, int height)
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
