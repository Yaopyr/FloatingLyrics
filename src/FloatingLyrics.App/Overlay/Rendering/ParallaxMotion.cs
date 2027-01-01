using System.Windows;
using System.Windows.Media.Media3D;
using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Placement;

namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// Per-line mouse parallax state: turns the cursor position into a target pose
/// and supplies the plane-to-window matrix the compositor must use this frame.
/// The first version follows the cursor immediately; the pose step is isolated
/// in <see cref="Advance"/> so the exponential follow of the next ticket can
/// replace its body without touching the callers.
/// </summary>
internal sealed class ParallaxMotion
{
    private const double AngleEpsilon = 1e-6;

    private readonly LineLayoutPlan _plan;
    private readonly PerspectivePose _basePose;
    private readonly double _yawMax;
    private readonly double _pitchMax;
    private readonly Rect _visibleRect;
    private PerspectivePose _current;
    private PerspectivePose _target;

    public ParallaxMotion(LineLayoutPlan plan, AnimationSettings animation)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(animation);

        _plan = plan;
        _basePose = plan.BasePose;
        _yawMax = animation.PerspectiveYawMax;
        _pitchMax = animation.PerspectivePitchMax;
        _visibleRect = plan.VisibleRectDip;
        Active = animation.PerspectiveParallax
            && plan.PerspectiveEnabled
            && _visibleRect.Width > 0
            && _visibleRect.Height > 0;
        _current = _basePose;
        _target = _basePose;
        PlaneToWindow = plan.PlaneToWindow;
    }

    /// <summary>True when this line participates in mouse parallax.</summary>
    public bool Active { get; }

    /// <summary>Pose to render right now.</summary>
    public PerspectivePose Current => _current;

    /// <summary>Pose the cursor currently asks for.</summary>
    public PerspectivePose Target => _target;

    /// <summary>Matrix the compositor has to use for <see cref="Current"/>.</summary>
    public Matrix3D PlaneToWindow { get; private set; }

    /// <summary>
    /// True while the rendered pose has not caught up with the cursor target,
    /// i.e. while this line needs another frame even if nothing else animates.
    /// With the instant follow of this version it is true only between
    /// <see cref="SetCursor"/> and <see cref="Advance"/>.
    /// </summary>
    public bool NeedsFrame => Active && !SamePose(_current, _target);

    /// <summary>
    /// Updates the target pose for a cursor at
    /// (<paramref name="cursorX"/>, <paramref name="cursorY"/>) in this line's
    /// window-content DIPs. Returns true when the target changed.
    /// </summary>
    public bool SetCursor(double cursorX, double cursorY)
    {
        if (!Active)
        {
            return false;
        }

        var target = PerspectiveLayout.ParallaxPose(
            _basePose,
            _yawMax,
            _pitchMax,
            cursorX,
            cursorY,
            _visibleRect.X,
            _visibleRect.Y,
            _visibleRect.Width,
            _visibleRect.Height);
        if (SamePose(target, _target))
        {
            return false;
        }

        _target = target;
        return true;
    }

    /// <summary>
    /// Updates the target from the global cursor in physical pixels, using the
    /// layout the line was actually placed at: the surface top-left
    /// (<paramref name="anchor"/>) plus the transparent border inside the
    /// surface (<paramref name="offsetX"/>, <paramref name="offsetY"/>) locate
    /// the window content, and <paramref name="dpiScale"/> is the DPI of the
    /// monitor the line lives on. The distance is therefore measured in
    /// physical pixels and only then converted to that monitor's DIPs, so a
    /// cursor on another monitor (with another scaling) cannot be mistaken for
    /// a nearby one.
    /// </summary>
    public bool SetCursorPixels(
        double cursorX,
        double cursorY,
        PixelRect anchor,
        double offsetX,
        double offsetY,
        double dpiScale)
    {
        if (!Active)
        {
            return false;
        }

        var scale = dpiScale > 0 ? dpiScale : 1.0;
        var localX = anchor.X + offsetX;
        var localY = anchor.Y + offsetY;
        return SetCursor((cursorX - localX) / scale, (cursorY - localY) / scale);
    }

    /// <summary>
    /// Drops any tilt and returns to the base pose, e.g. while the overlay is
    /// hidden so a re-shown line never flashes a stale angle.
    /// </summary>
    public void Reset()
    {
        _current = _basePose;
        _target = _basePose;
        PlaneToWindow = _plan.PlaneToWindow;
    }

    /// <summary>
    /// Moves the rendered pose towards the target and refreshes the matrix.
    /// Returns true when the rendered pose changed, so the caller knows the
    /// surface must be re-composited even if nothing else animates.
    /// </summary>
    public bool Advance()
    {
        if (!NeedsFrame)
        {
            return false;
        }

        _current = _target;
        PlaneToWindow = PerspectiveProjection.BuildPlaneToWindow(_plan, _current);
        return true;
    }

    private static bool SamePose(PerspectivePose left, PerspectivePose right) =>
        Math.Abs(left.YawDegrees - right.YawDegrees) < AngleEpsilon
        && Math.Abs(left.PitchDegrees - right.PitchDegrees) < AngleEpsilon
        && Math.Abs(left.RollDegrees - right.RollDegrees) < AngleEpsilon
        && Math.Abs(left.PerspectiveStrength - right.PerspectiveStrength) < AngleEpsilon;
}
