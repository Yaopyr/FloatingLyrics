using System.Windows;
using System.Windows.Media.Media3D;
using FloatingLyrics.Core.Lyrics;
using Size = System.Windows.Size;

namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// One baked glyph placed on the line's plane. <see cref="Left"/> / <see cref="Top"/>
/// are the bitmap's top-left corner in plane space (the texture-DIP space that
/// <see cref="LineLayoutPlan.PlaneToWindow"/> maps to the window), so the plane
/// margin, the leading space and the jitter are already baked in.
/// <see cref="Bitmap"/> is the composite glyph for Standard and material
/// fallback styles, or the glass shell overlay for glass styles; in glass mode
/// <see cref="Mask"/> carries the matching fill mask with identical pixel
/// geometry and is <c>null</c> for every other render mode.
/// </summary>
public sealed record GlyphPlacement(
    int UnitIndex,
    GlyphBitmap Bitmap,
    double Left,
    double Top,
    double RestingRotation,
    GlyphBitmap? Mask = null);

/// <summary>
/// Immutable layout of one lyric line: where every baked glyph and the
/// translation sit on the plane, how large that plane and the window content
/// are, and the matrix that projects plane coordinates into window DIPs.
/// Holds no WPF elements, so the compositor can consume it off the UI thread.
/// </summary>
/// <param name="TextureScale">Texel density of the plane relative to DIPs (2 for 3D).</param>
/// <param name="PlaneToWindow">
/// Plane-space to window-content DIP transform; apply it to a <see cref="Point4D"/>
/// and divide by <see cref="Point4D.W"/> (the projection carries perspective).
/// </param>
/// <param name="ContentSize">Window content size in DIPs, including the safety offset.</param>
/// <param name="PerspectiveEnabled">
/// True when the layout went through the 3D projection; only then can a
/// per-frame pose rebuild <see cref="PlaneToWindow"/> from the metadata below.
/// </param>
/// <param name="BasePose">
/// Pose the layout projected with. Mouse parallax starts from it and adds its
/// increment on top; roll and perspective strength never change.
/// </param>
/// <param name="PivotX">Rotation pivot in plane space, reused by every frame matrix.</param>
/// <param name="PivotY">Rotation pivot in plane space, reused by every frame matrix.</param>
/// <param name="ViewOffsetX">
/// Final content-DIP translation of the projection chain. The mouse envelope
/// leaves the base projection centred inside <see cref="ContentSize"/>.
/// </param>
/// <param name="ViewOffsetY">Vertical twin of <see cref="ViewOffsetX"/>.</param>
/// <param name="VisibleRectDip">
/// The visible lyric rect (layout rect under the base pose) in window-content
/// DIPs, excluding the transparent window padding and the exit margin. Mouse
/// proximity and normalisation are measured against it. Empty when the layout
/// has no 3D projection.
/// </param>
/// <param name="TranslationMask">
/// Glass mode only: the fill mask of <see cref="Translation"/>, with the same
/// pixel geometry. <c>null</c> for Standard and material fallback plans.
/// </param>
public sealed record LineLayoutPlan(
    IReadOnlyList<GlyphPlacement> Glyphs,
    GlyphBitmap? Translation,
    double TranslationLeft,
    double TranslationTop,
    double TranslationOpacity,
    double LayoutWidth,
    double LayoutHeight,
    double PlaneWidth,
    double PlaneHeight,
    double PlaneMarginX,
    double PlaneMarginY,
    double TextureScale,
    Matrix3D PlaneToWindow,
    Size ContentSize,
    bool PerspectiveEnabled = false,
    PerspectivePose BasePose = default,
    double PivotX = 0,
    double PivotY = 0,
    double ViewOffsetX = 0,
    double ViewOffsetY = 0,
    Rect VisibleRectDip = default,
    GlyphBitmap? TranslationMask = null)
{
    /// <summary>
    /// True when the plan was laid out for the glass render mode: every glyph
    /// (and the translation) carries a fill mask next to the shell overlay in
    /// <see cref="GlyphPlacement.Bitmap"/> / <see cref="Translation"/>, ready
    /// for <see cref="LineCompositor.RenderGlass"/>.
    /// </summary>
    public bool HasGlassLayers
    {
        get
        {
            if (Glyphs.Any(glyph => glyph.Mask is not null))
            {
                return true;
            }

            return TranslationMask is not null;
        }
    }
}
