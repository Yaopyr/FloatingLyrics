using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.Core.Placement;

namespace FloatingLyrics.App.Tests.Overlay;

/// <summary>
/// Covers the window-free render surface: DIP-to-pixel sizing, forwarding of a
/// finished frame to the presenter and idempotent disposal.
/// </summary>
public class LineRenderSurfaceTests
{
    [Fact]
    public void Constructor_ScalesContentDipToPixels()
    {
        var presenter = new FakeLayerPresenter();
        using var surface = new LineRenderSurface(new Size(200, 100), dpi: 2, presenter);

        Assert.Equal(400, surface.PixelWidth);
        Assert.Equal(200, surface.PixelHeight);
    }

    [Fact]
    public void Submit_ForwardsPixelsSizeBoundsAndOpacity()
    {
        var presenter = new FakeLayerPresenter();
        var pixels = new byte[400 * 200 * 4];
        var bounds = new PixelRect(12, 34, 400, 200);
        using var surface = new LineRenderSurface(new Size(200, 100), dpi: 2, presenter);
        surface.PlaceAt(bounds);

        surface.Submit(pixels, 0.5);

        var call = Assert.Single(presenter.Presents);
        Assert.Same(pixels, call.Pixels);
        Assert.Equal(400, call.Width);
        Assert.Equal(200, call.Height);
        Assert.Equal(bounds, call.Bounds);
        Assert.Equal(0.5, call.Opacity);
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
        var sample = new LineSample([new GlyphFrame(1, 0, 0, 0, 1, true)], 0, 0, 0, 1, 1, 0);
        var compositor = new LineCompositor(32, 32);

        compositor.Render(plan, sample, dpiScale: 1, surfaceOpacity: 1, offsetX: 10, offsetY: 20);

        Assert.Equal(255, compositor.Pixels[(20 * 32 + 10) * 4 + 3]);
        Assert.Equal(255, compositor.Pixels[(23 * 32 + 13) * 4 + 3]);
        Assert.Equal(0, compositor.Pixels[(20 * 32 + 9) * 4 + 3]);
        Assert.Equal(0, compositor.Pixels[(19 * 32 + 10) * 4 + 3]);
    }

    [Fact]
    public void LayerFade_IsCarriedByThePresenterNotTheCompositor()
    {
        // The integration path neutralizes the sample layer opacity before
        // compositing, so the exit fade is applied exactly once, by the
        // presenter. Feeding the faded sample to the compositor would square it.
        var bitmap = CreateWhiteBitmap(4, 4);
        var plan = CreatePlan(bitmap);
        var sample = new LineSample([new GlyphFrame(1, 0, 0, 0, 1, true)], 0, 0, 0, 1, 0.5, 0);
        var compositor = new LineCompositor(8, 8);
        var presenter = new FakeLayerPresenter();
        using var surface = new LineRenderSurface(new Size(8, 8), dpi: 1, presenter);

        compositor.Render(plan, sample with { Opacity = 1 }, dpiScale: 1, surfaceOpacity: 1);
        surface.Submit(compositor.Pixels, sample.Opacity);

        Assert.Equal(255, compositor.Pixels[3]);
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
        public List<(byte[] Pixels, int Width, int Height, PixelRect Bounds, double Opacity)> Presents { get; } =
            [];

        public int DisposeCount { get; private set; }

        public void Present(byte[] pixels, int width, int height, PixelRect bounds, double opacity) =>
            Presents.Add((pixels, width, height, bounds, opacity));

        public void Show()
        {
        }

        public void Hide()
        {
        }

        public void Dispose() => DisposeCount++;
    }
}
