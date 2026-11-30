using System.Windows;
using System.Windows.Media.Media3D;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// Destination quad of one plane bitmap (a glyph or the translation) in device
/// pixels, together with the opacity that applies to it. The corners follow the
/// bitmap order: top-left, top-right, bottom-right, bottom-left.
/// <see cref="Opacity"/> is the glyph-level opacity only (pop, scatter or the
/// translation fade); the line exit fade and the style opacity are applied once
/// over the whole buffer by the compositor.
/// </summary>
public readonly record struct GlyphQuad(Point[] Corners, double Opacity)
{
    /// <summary>
    /// Applies the glyph transform about the glyph centre, the line transform
    /// about the layout centre and <paramref name="planeToWindow"/>, then scales
    /// window DIPs to device pixels.
    /// </summary>
    /// <param name="planeToWindow">Plane-space to window-content DIP transform.</param>
    /// <param name="glyphBounds">Bitmap rect in plane space, plane margins included.</param>
    /// <param name="frame">Per-glyph scale, rotation, offset and opacity.</param>
    /// <param name="layoutSize">
    /// Size of the line's plane in plane space. The plane margins are symmetric,
    /// so the plane centre is the layout centre the line transform revolves
    /// around.
    /// </param>
    /// <param name="line">Line-level offset, rotation and scale.</param>
    /// <param name="dpiScale">Window DIP to device pixel scale.</param>
    public static GlyphQuad Project(
        in Matrix3D planeToWindow,
        Rect glyphBounds,
        GlyphFrame frame,
        Size layoutSize,
        LineSample line,
        double dpiScale)
    {
        var glyphCentreX = glyphBounds.Left + glyphBounds.Width / 2;
        var glyphCentreY = glyphBounds.Top + glyphBounds.Height / 2;
        var layoutCentreX = layoutSize.Width / 2;
        var layoutCentreY = layoutSize.Height / 2;

        // Local functions cannot capture an `in` parameter, so copy the matrix
        // once; it is a plain 4x4 struct.
        var projection = planeToWindow;

        var glyphRadians = frame.Rotation * Math.PI / 180;
        var glyphCos = Math.Cos(glyphRadians);
        var glyphSin = Math.Sin(glyphRadians);
        var lineRadians = line.LineRotation * Math.PI / 180;
        var lineCos = Math.Cos(lineRadians);
        var lineSin = Math.Sin(lineRadians);

        var corners = new Point[4];
        corners[0] = ProjectCorner(glyphBounds.Left, glyphBounds.Top);
        corners[1] = ProjectCorner(glyphBounds.Right, glyphBounds.Top);
        corners[2] = ProjectCorner(glyphBounds.Right, glyphBounds.Bottom);
        corners[3] = ProjectCorner(glyphBounds.Left, glyphBounds.Bottom);

        return new GlyphQuad(corners, frame.Opacity);

        Point ProjectCorner(double x, double y)
        {
            // Glyph-local: scale and rotate around the glyph centre, then add
            // the pop/shake/exit displacement, which is already in plane units.
            var localX = (x - glyphCentreX) * frame.Scale;
            var localY = (y - glyphCentreY) * frame.Scale;
            var planeX = glyphCentreX + localX * glyphCos - localY * glyphSin + frame.OffsetX;
            var planeY = glyphCentreY + localX * glyphSin + localY * glyphCos + frame.OffsetY;

            // Line: the motion layer rotates first, then translates, then the
            // exit shrink scales the translated result before moving back to the
            // layout centre (RenderTransformOrigin 0.5,0.5).
            var lineX = planeX - layoutCentreX;
            var lineY = planeY - layoutCentreY;
            var rotatedX = lineX * lineCos - lineY * lineSin + line.LineOffsetX;
            var rotatedY = lineX * lineSin + lineY * lineCos + line.LineOffsetY;
            planeX = layoutCentreX + rotatedX * line.LineScale;
            planeY = layoutCentreY + rotatedY * line.LineScale;

            var projected = projection.Transform(new Point4D(planeX, planeY, 0, 1));
            var w = Math.Abs(projected.W) < 1e-9 ? 1e-9 : projected.W;
            return new Point(projected.X / w * dpiScale, projected.Y / w * dpiScale);
        }
    }
}
