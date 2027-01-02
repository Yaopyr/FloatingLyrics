using System.Windows;
using FloatingLyrics.Core.Placement;
using Size = System.Windows.Size;

namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// Owns the backing pixels of a layered surface and puts them on screen. The
/// compositor draws straight into <see cref="FrameBuffer"/>, so no managed frame
/// copy is needed between render and present. Kept behind an interface so the
/// surface logic can be tested without creating a real window.
/// </summary>
public interface ILayerPresenter : IDisposable
{
    /// <summary>
    /// Top-down premultiplied BGRA32 pixels of the presenter's own frame buffer,
    /// length <c>width * height * 4</c>.
    /// </summary>
    Span<byte> FrameBuffer { get; }

    /// <summary>
    /// Uploads the already-drawn <see cref="FrameBuffer"/> to
    /// <paramref name="bounds"/> and applies the combined layer opacity.
    /// </summary>
    void Present(PixelRect bounds, double opacity);

    void Show();

    void Hide();

    /// <summary>
    /// Re-asserts the window's topmost position without moving, resizing or
    /// activating it. Does nothing while the window is hidden.
    /// </summary>
    void BringToTop();
}

/// <summary>
/// One lyric line's drawable surface: pixel size, screen position, visibility
/// and forwarding to its presenter. It owns no WPF window or visual tree; the
/// presenter decides how the frame reaches the screen and owns the pixels.
/// </summary>
public sealed class LineRenderSurface : IDisposable
{
    private readonly ILayerPresenter _presenter;
    private readonly int _frameLength;
    private PixelRect _bounds;
    private int _presentedVersion;
    private bool _dirty = true;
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
    /// overlay whose buffer is a crop of the line snapshot.
    /// </summary>
    public LineRenderSurface(int pixelWidth, int pixelHeight, ILayerPresenter presenter)
    {
        ArgumentNullException.ThrowIfNull(presenter);
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelWidth, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelHeight, 1);

        PixelWidth = pixelWidth;
        PixelHeight = pixelHeight;
        _frameLength = pixelWidth * pixelHeight * 4;
        if (presenter.FrameBuffer.Length < _frameLength)
        {
            throw new ArgumentException(
                "The presenter's frame buffer is smaller than the surface.",
                nameof(presenter));
        }

        _presenter = presenter;
    }

    public int PixelWidth { get; }

    public int PixelHeight { get; }

    /// <summary>
    /// The real-glass presenter behind this surface, or <c>null</c> for the
    /// standard and material-fallback layered presenter. Glass lines render
    /// through <see cref="LineCompositor.RenderGlass"/> into
    /// <see cref="IGlassLayerPresenter.MaskBuffer"/> and <see cref="FrameBuffer"/>.
    /// </summary>
    public IGlassLayerPresenter? Glass => _presenter as IGlassLayerPresenter;

    /// <summary>Pixels the compositor/dust renderer draws into.</summary>
    public Span<byte> FrameBuffer
    {
        get
        {
            var buffer = _presenter.FrameBuffer;
            return buffer.Length >= _frameLength ? buffer[.._frameLength] : Span<byte>.Empty;
        }
    }

    /// <summary>
    /// True when the presenter must run again: the surface moved or its
    /// visibility changed since the last present, or the frame version advanced.
    /// </summary>
    public bool NeedsPresent(int frameVersion) =>
        !_disposed && (_dirty || frameVersion != _presentedVersion);

    /// <summary>
    /// Marks the drawn pixels stale so the next present uploads them again even
    /// though the frame version did not change. Used when only the projection
    /// matrix moved (mouse parallax), leaving the timeline untouched.
    /// </summary>
    public void Invalidate()
    {
        if (_disposed)
        {
            return;
        }

        _dirty = true;
    }

    /// <summary>
    /// Presents the drawn frame at the current bounds. Whether a frame is needed
    /// is decided by the caller through <see cref="NeedsPresent"/>; calling this
    /// method always uploads, so active animation frames are never skipped after
    /// the first upload, while fading and dust frames keep reaching the screen.
    /// </summary>
    /// <returns>True when the presenter was called.</returns>
    public bool Present(double opacity, int frameVersion)
    {
        if (_disposed)
        {
            return false;
        }

        _presenter.Present(_bounds, opacity);
        _dirty = false;
        _presentedVersion = frameVersion;
        return true;
    }

    /// <summary>Moves the surface; the next present shows the new position.</summary>
    public void PlaceAt(PixelRect rect)
    {
        if (_disposed)
        {
            return;
        }

        _bounds = rect;
        _dirty = true;
    }

    public void Show()
    {
        if (_disposed)
        {
            return;
        }

        _presenter.Show();
        _dirty = true;
    }

    public void Hide()
    {
        if (_disposed)
        {
            return;
        }

        _presenter.Hide();
        _dirty = true;
    }

    public void BringToTop()
    {
        if (_disposed)
        {
            return;
        }

        _presenter.BringToTop();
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
