using System.Windows;
using System.Windows.Media.Media3D;
using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.Core.Lyrics;
using Point = System.Windows.Point;

namespace FloatingLyrics.App.Overlay;

internal static class PerspectiveProjection
{
    /// <summary>
    /// Builds the plane transform. <paramref name="width"/> / <paramref name="height"/>
    /// are retained for call-site symmetry with the plane rect, but no longer
    /// drive the rotation: <paramref name="pivotX"/> / <paramref name="pivotY"/>
    /// now determine the rotation center, so a line can tilt around a seeded
    /// off-center point instead of its content center.
    /// <paramref name="perspectiveWidth"/> sets the perspective distance so an
    /// oversized texture margin does not dilute the content's tilt.
    /// <paramref name="depthWidth"/> / <paramref name="depthHeight"/> describe
    /// the full texture extents, keeping every plane corner in front of the eye
    /// even when the distance comes from the shorter content width.
    /// </summary>
    public static Matrix3D CreateMatrix(
        double width,
        double height,
        double perspectiveWidth,
        double depthWidth,
        double depthHeight,
        PerspectivePose pose,
        double pivotX,
        double pivotY)
    {
        var distance = PerspectiveLayout.PerspectiveDistance(perspectiveWidth, depthWidth, depthHeight, pose);

        var matrix = Matrix3D.Identity;
        matrix.Append(Translation(-pivotX, -pivotY, 0));
        matrix.Append(Rotation(new Vector3D(1, 0, 0), pose.PitchDegrees));
        matrix.Append(Rotation(new Vector3D(0, 1, 0), pose.YawDegrees));
        matrix.Append(Rotation(new Vector3D(0, 0, 1), pose.RollDegrees));
        matrix.Append(Translation(pivotX, pivotY, 0));

        // Perspective must be composed after the rotations: a flat plane at
        // z = 0 only gains foreshortening once the rotation gives it depth.
        var perspective = Matrix3D.Identity;
        perspective.M34 = -1.0 / distance;
        matrix.Append(perspective);
        return matrix;
    }

    /// <summary>
    /// Rebuilds the plane-to-window matrix for one frame from the layout's
    /// stored metadata: the same translation out of the plane margin, the same
    /// projection parameters (layout size, plane extents, pivot, perspective
    /// distance) and the same final placement and texture downscale as the
    /// layout used, with <paramref name="pose"/> substituted for the base pose.
    /// Only the projection segment changes, so a per-frame pose never relays
    /// out, re-bakes glyphs or resizes the window. At the base pose the result
    /// equals <see cref="LineLayoutPlan.PlaneToWindow"/>; a plan without a 3D
    /// projection keeps its flat matrix.
    /// </summary>
    public static Matrix3D BuildPlaneToWindow(LineLayoutPlan plan, PerspectivePose pose)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!plan.PerspectiveEnabled)
        {
            return plan.PlaneToWindow;
        }

        var projection = CreateMatrix(
            plan.LayoutWidth,
            plan.LayoutHeight,
            plan.LayoutWidth,
            plan.PlaneWidth,
            plan.PlaneHeight,
            pose,
            plan.PivotX,
            plan.PivotY);

        return ComposePlaneToWindow(
            projection,
            plan.PlaneMarginX,
            plan.PlaneMarginY,
            plan.TextureScale,
            plan.ViewOffsetX,
            plan.ViewOffsetY);
    }

    /// <summary>
    /// The single plane-to-window chain shared by the layout builder and the
    /// per-frame matrix rebuild:
    ///   1. shift the plane margin away so the layout occupies [0, layout] like
    ///      the projected content bounds (pass 0 for a flat 2D layout, which has
    ///      no 3D margin shift),
    ///   2. apply the projection matrix,
    ///   3. shrink the 2x texture back to DIPs,
    ///   4. move the projected bounds to <paramref name="viewOffsetX"/> /
    ///      <paramref name="viewOffsetY"/> (the safety border, or the centre of
    ///      the mouse envelope).
    /// Keeping one chain means a per-frame pose matrix can never drift from the
    /// layout matrix at the base pose.
    /// </summary>
    public static Matrix3D ComposePlaneToWindow(
        Matrix3D projection,
        double planeMarginX,
        double planeMarginY,
        double textureScale,
        double viewOffsetX,
        double viewOffsetY)
    {
        var matrix = Matrix3D.Identity;
        matrix.Translate(new Vector3D(-planeMarginX, -planeMarginY, 0));
        matrix.Append(projection);
        if (textureScale != 1)
        {
            var inverse = 1 / textureScale;
            matrix.Append(new Matrix3D(
                inverse, 0, 0, 0,
                0, inverse, 0, 0,
                0, 0, 1, 0,
                0, 0, 0, 1));
        }

        matrix.Translate(new Vector3D(viewOffsetX, viewOffsetY, 0));
        return matrix;
    }

    /// <summary>
    /// Seeded pivot for one line: a stable point inside the central 20%–80%
    /// band of the plane, so the line never spins around an extreme edge.
    /// </summary>
    public static (double X, double Y) ResolvePivot(int seed, double width, double height) =>
        (
            width * (0.2 + GlyphSizeRandom.Unit(seed, 0) * 0.6),
            height * (0.2 + GlyphSizeRandom.Unit(seed, 1) * 0.6));

    public static Rect ProjectBounds(Matrix3D matrix, Rect bounds)
    {
        var topLeft = Project(matrix, bounds.Left, bounds.Top);
        var topRight = Project(matrix, bounds.Right, bounds.Top);
        var bottomLeft = Project(matrix, bounds.Left, bounds.Bottom);
        var bottomRight = Project(matrix, bounds.Right, bounds.Bottom);

        var minX = Math.Min(Math.Min(topLeft.X, topRight.X), Math.Min(bottomLeft.X, bottomRight.X));
        var minY = Math.Min(Math.Min(topLeft.Y, topRight.Y), Math.Min(bottomLeft.Y, bottomRight.Y));
        var maxX = Math.Max(Math.Max(topLeft.X, topRight.X), Math.Max(bottomLeft.X, bottomRight.X));
        var maxY = Math.Max(Math.Max(topLeft.Y, topRight.Y), Math.Max(bottomLeft.Y, bottomRight.Y));
        return new Rect(minX, minY, maxX - minX, maxY - minY);
    }

    private static Point Project(Matrix3D matrix, double x, double y)
    {
        var p = matrix.Transform(new Point4D(x, y, 0, 1));
        var w = Math.Abs(p.W) < 1e-6 ? 1 : p.W;
        return new Point(p.X / w, p.Y / w);
    }

    private static Matrix3D Translation(double x, double y, double z)
    {
        var matrix = Matrix3D.Identity;
        matrix.Translate(new Vector3D(x, y, z));
        return matrix;
    }

    private static Matrix3D Rotation(Vector3D axis, double degrees)
    {
        var matrix = Matrix3D.Identity;
        matrix.Rotate(new Quaternion(axis, degrees));
        return matrix;
    }
}
