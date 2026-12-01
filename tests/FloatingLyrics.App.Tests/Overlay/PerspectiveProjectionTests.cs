using System.Windows;
using System.Windows.Media.Media3D;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.Core.Lyrics;

namespace FloatingLyrics.App.Tests.Overlay;

/// <summary>
/// Locks down the plane transform: the rotation happens around an arbitrary
/// pivot so a line can tilt around a point other than its content center.
/// </summary>
public class PerspectiveProjectionTests
{
    [Fact]
    public void Matrix_KeepsThePivotFixed()
    {
        var pose = new PerspectivePose(35, -20, 12, 0.7);
        const double pivotX = 41;
        const double pivotY = 17;

        var matrix = PerspectiveProjection.CreateMatrix(
            300, 120, 300, 420, 260, pose, pivotX, pivotY);

        var projected = Project(matrix, pivotX, pivotY);
        Assert.Equal(pivotX, projected.X, 6);
        Assert.Equal(pivotY, projected.Y, 6);
    }

    [Fact]
    public void OffCenterPivot_MovesAProjectedCorner()
    {
        var pose = new PerspectivePose(-24, 15, 8, 0.6);
        const double width = 300;
        const double height = 120;

        var centered = PerspectiveProjection.CreateMatrix(
            width, height, width, 420, 260, pose, width / 2, height / 2);
        var offCenter = PerspectiveProjection.CreateMatrix(
            width, height, width, 420, 260, pose, 30, 20);

        var centeredCorner = Project(centered, 0, 0);
        var offCenterCorner = Project(offCenter, 0, 0);

        Assert.True(
            Math.Abs(centeredCorner.X - offCenterCorner.X) > 1e-3
            || Math.Abs(centeredCorner.Y - offCenterCorner.Y) > 1e-3,
            $"Expected different projections, got ({centeredCorner.X}, {centeredCorner.Y}) "
            + $"and ({offCenterCorner.X}, {offCenterCorner.Y}).");
    }

    [Fact]
    public void MaxPose_OffCenterPivot_ProjectsEveryContentCornerInFrontOfTheEye()
    {
        // Strength 1 is the closest eye; together with the maximum angles this
        // is the worst case for a corner sliding behind the projection plane.
        var pose = new PerspectivePose(60, -40, 20, 1);
        const double width = 320;
        const double height = 96;
        const double exitMargin = 112;

        var matrix = PerspectiveProjection.CreateMatrix(
            width,
            height,
            width,
            width + exitMargin * 2,
            height + exitMargin * 2,
            pose,
            width * 0.2,
            height * 0.8);

        var content = new Rect(0, 0, width, height);
        var bounds = PerspectiveProjection.ProjectBounds(matrix, content);

        Assert.True(double.IsFinite(bounds.Width) && bounds.Width > 0);
        Assert.True(double.IsFinite(bounds.Height) && bounds.Height > 0);

        Point[] corners = [content.TopLeft, content.TopRight, content.BottomRight, content.BottomLeft];
        foreach (var corner in corners)
        {
            var projected = matrix.Transform(new Point4D(corner.X, corner.Y, 0, 1));
            Assert.True(projected.W > 0, $"Corner ({corner.X}, {corner.Y}) fell behind the eye.");

            var x = projected.X / projected.W;
            var y = projected.Y / projected.W;
            Assert.True(double.IsFinite(x) && double.IsFinite(y));
            Assert.InRange(x, bounds.Left - 1e-6, bounds.Right + 1e-6);
            Assert.InRange(y, bounds.Top - 1e-6, bounds.Bottom + 1e-6);
        }
    }

    [Fact]
    public void MaxPose_OffCenterPivot_ProjectsAnActualGlyphRectInsideTheBounds()
    {
        // Project a real glyph-sized rect (not just the content rect) through the
        // max pose with an off-center pivot: every corner stays in front of the
        // eye and inside the projected content bounds.
        var pose = new PerspectivePose(60, -40, 20, 1);
        const double width = 320;
        const double height = 96;
        const double exitMargin = 112;

        var matrix = PerspectiveProjection.CreateMatrix(
            width,
            height,
            width,
            width + exitMargin * 2,
            height + exitMargin * 2,
            pose,
            width * 0.2,
            height * 0.8);

        var content = new Rect(0, 0, width, height);
        var bounds = PerspectiveProjection.ProjectBounds(matrix, content);

        var glyph = new Rect(40, 10, 64, 64);
        Point[] corners = [glyph.TopLeft, glyph.TopRight, glyph.BottomRight, glyph.BottomLeft];
        foreach (var corner in corners)
        {
            var projected = matrix.Transform(new Point4D(corner.X, corner.Y, 0, 1));
            Assert.True(projected.W > 0, $"Glyph corner ({corner.X}, {corner.Y}) fell behind the eye.");

            var x = projected.X / projected.W;
            var y = projected.Y / projected.W;
            Assert.True(double.IsFinite(x) && double.IsFinite(y));
            Assert.InRange(x, bounds.Left - 1e-3, bounds.Right + 1e-3);
            Assert.InRange(y, bounds.Top - 1e-3, bounds.Bottom + 1e-3);
        }
    }

    [Fact]
    public void OffCenterPivots_DoNotInflateTheProjectedContentSize()
    {
        // Moving the pivot only rotates around a different point; it must not be
        // answered with extra texture margin, so the projected content size stays
        // close to the centered-pivot size.
        var pose = new PerspectivePose(15, -10, 4, 0.6);
        const double width = 320;
        const double height = 96;
        const double exitMargin = 112;
        var content = new Rect(0, 0, width, height);

        Matrix3D Build(double pivotX, double pivotY) => PerspectiveProjection.CreateMatrix(
            width,
            height,
            width,
            width + exitMargin * 2,
            height + exitMargin * 2,
            pose,
            pivotX,
            pivotY);

        var centered = PerspectiveProjection.ProjectBounds(Build(width / 2, height / 2), content);
        (double X, double Y)[] offCenters =
        [
            (width * 0.2, height * 0.8),
            (width * 0.8, height * 0.2),
            (width * 0.35, height * 0.35),
        ];

        foreach (var (pivotX, pivotY) in offCenters)
        {
            var bounds = PerspectiveProjection.ProjectBounds(Build(pivotX, pivotY), content);

            Assert.True(
                Math.Abs(bounds.Width - centered.Width) < width * 0.25,
                $"Width changed from {centered.Width} to {bounds.Width} for pivot ({pivotX}, {pivotY}).");
            Assert.True(
                Math.Abs(bounds.Height - centered.Height) < height * 0.25,
                $"Height changed from {centered.Height} to {bounds.Height} for pivot ({pivotX}, {pivotY}).");
        }
    }

    [Fact]
    public void ZeroPose_IsIdentity()
    {
        var matrix = PerspectiveProjection.CreateMatrix(
            200, 100, 200, 300, 180, default, 53, 17);

        var projected = Project(matrix, 10, 20);
        Assert.Equal(10, projected.X, 6);
        Assert.Equal(20, projected.Y, 6);
    }

    [Fact]
    public void ResolvePivot_IsStableAndInsideTheCentralBand()
    {
        const double width = 400;
        const double height = 120;

        var first = PerspectiveProjection.ResolvePivot(7, width, height);
        var second = PerspectiveProjection.ResolvePivot(7, width, height);

        Assert.Equal(first.X, second.X);
        Assert.Equal(first.Y, second.Y);
        Assert.InRange(first.X, width * 0.2, width * 0.8);
        Assert.InRange(first.Y, height * 0.2, height * 0.8);

        var other = PerspectiveProjection.ResolvePivot(8, width, height);
        Assert.True(
            other.X != first.X || other.Y != first.Y,
            "Different seeds should resolve different pivots.");
    }

    private static Point Project(Matrix3D matrix, double x, double y)
    {
        var projected = matrix.Transform(new Point4D(x, y, 0, 1));
        var w = Math.Abs(projected.W) < 1e-9 ? 1 : projected.W;
        return new Point(projected.X / w, projected.Y / w);
    }
}
