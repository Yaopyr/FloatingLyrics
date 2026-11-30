using System.Windows;
using FloatingLyrics.Core.Placement;
using Size = System.Windows.Size;

namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// Receives the finished frame of a <see cref="LineRenderSurface"/> and owns the
/// native resources that put it on screen. Kept behind an interface so the
/// surface logic can be tested without creating a real window.
/// </summary>
public interface ILayerPresenter : IDisposable
{
    /// <summary>
    /// Uploads one premultiplied BGRA32 frame of <paramref name="width"/> x
    /// <paramref name="height"/> pixels to <paramref name="bounds"/> and applies
    /// the combined layer opacity.
    /// </summary>
    void Present(byte[] pixels, int width, int height, PixelRect bounds, double opacity);

    void Show();

    void Hide();
}

/// <summary>
/// One lyric line's drawable surface: pixel size, screen position, visibility
/// and forwarding of finished pixels to its presenter. It owns no WPF window or
/// visual tree; the presenter decides how the frame reaches the screen.
/// </summary>
public sealed class LineRenderSurface : IDisposable
{
    private readonly ILayerPresenter _presenter;
    private PixelRect _bounds;
    private bool _disposed;

    /// <summary>
    /// Creates a surface whose pixel size is <paramref name="contentDip"/>
    /// scaled by <paramref name="dpi"/> and rounded up, so no content edge is
    /// clipped by a fractional device pixel.
    /// </summary>
    public LineRenderSurface(Size contentDip, double dpi, ILayerPresenter presenter)
        : this(
            Math.Max(1, (int)Math.Ceiling(contentDip.Width * (dpi > 0 ? dpi : 1.0))),
            Math.Max(1, (int)Math.Ceiling(contentDip.Height * (dpi > 0 ? dpi : 1.0))),
            presenter)
    {
    }

    /// <summary>
    /// Creates a surface with an explicit device-pixel size, used by the dust
    /// overlay whose buffer is a snapshot plus a fixed margin.
    /// </summary>
    public LineRenderSurface(int pixelWidth, int pixelHeight, ILayerPresenter presenter)
    {
        ArgumentNullException.ThrowIfNull(presenter);
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelWidth, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelHeight, 1);

        PixelWidth = pixelWidth;
        PixelHeight = pixelHeight;
        _presenter = presenter;
    }

    public int PixelWidth { get; }

    public int PixelHeight { get; }

    /// <summary>Forwards a finished frame to the presenter at the current bounds.</summary>
    public void Submit(byte[] pixels, double opacity)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        if (_disposed)
        {
            return;
        }

        _presenter.Present(pixels, PixelWidth, PixelHeight, _bounds, opacity);
    }

    /// <summary>Moves the surface; the next submit presents the new position.</summary>
    public void PlaceAt(PixelRect rect)
    {
        if (_disposed)
        {
            return;
        }

        _bounds = rect;
    }

    public void Show()
    {
        if (_disposed)
        {
            return;
        }

        _presenter.Show();
    }

    public void Hide()
    {
        if (_disposed)
        {
            return;
        }

        _presenter.Hide();
    }

    public void Close() => Dispose();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _presenter.Dispose();
    }
}
