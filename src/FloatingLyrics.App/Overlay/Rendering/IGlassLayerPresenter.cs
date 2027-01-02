namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// A layer presenter that renders real host-backdrop glass: instead of one
/// premultiplied software frame it takes the two registered software layers of
/// <see cref="LineCompositor.RenderGlass"/> — <see cref="MaskBuffer"/> (white
/// fill coverage used as the composition mask) and <see cref="ILayerPresenter.FrameBuffer"/>
/// (the shell overlay composited above the glass) — and puts them on screen
/// through a composition visual tree. <see cref="LineRenderSurface"/> and the
/// overlay's placement, visibility, topmost and opacity handling work
/// unchanged through the inherited <see cref="ILayerPresenter"/> members.
/// </summary>
public interface IGlassLayerPresenter : ILayerPresenter
{
    /// <summary>
    /// Top-down white premultiplied BGRA32 fill mask (R = G = B = A = coverage),
    /// length <c>width * height * 4</c>; the compositor draws the fill mask of
    /// <see cref="LineCompositor.RenderGlass"/> straight into this span.
    /// </summary>
    Span<byte> MaskBuffer { get; }
}
