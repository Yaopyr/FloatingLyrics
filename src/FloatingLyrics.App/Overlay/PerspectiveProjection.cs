using System.Windows;
using System.Windows.Media.Media3D;
using FloatingLyrics.Core.Lyrics;
using Point = System.Windows.Point;

namespace FloatingLyrics.App.Overlay;

internal static class PerspectiveProjection
{
    public static Matrix3D CreateMatrix(double width, double height, PerspectivePose pose) =>
        CreateMatrix(width, height, width, width, height, pose);

    public static Matrix3D CreateMatrix(
        double width,
        double height,
        double perspectiveWidth,
        PerspectivePose pose) =>
        CreateMatrix(width, height, perspectiveWidth, width, height, pose);

    /// <summary>
    /// Builds the plane transform. <paramref name="width"/> / <paramref name="height"/>
    /// locate the rotation pivot at the content center, while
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
        PerspectivePose pose)
    {
        var cx = width / 2;
        var cy = height / 2;
        var distance = Math.Max(
            1,
            perspectiveWidth * PerspectiveLayout.PerspectiveDistanceFactor(pose.PerspectiveStrength));

        var radians = Math.PI / 180;
        var maxDepth = depthWidth / 2 * Math.Abs(Math.Sin(pose.YawDegrees * radians))
            + depthHeight / 2 * Math.Abs(Math.Sin(pose.PitchDegrees * radians));
        distance = Math.Max(distance, maxDepth * 1.15);

        var matrix = Matrix3D.Identity;
        matrix.Append(Translation(-cx, -cy, 0));
        matrix.Append(Rotation(new Vector3D(1, 0, 0), pose.PitchDegrees));
        matrix.Append(Rotation(new Vector3D(0, 1, 0), pose.YawDegrees));
        matrix.Append(Rotation(new Vector3D(0, 0, 1), pose.RollDegrees));
        matrix.Append(Translation(cx, cy, 0));

        // Perspective must be composed after the rotations: a flat plane at
        // z = 0 only gains foreshortening once the rotation gives it depth.
        var perspective = Matrix3D.Identity;
        perspective.M34 = -1.0 / distance;
        matrix.Append(perspective);
        return matrix;
    }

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
