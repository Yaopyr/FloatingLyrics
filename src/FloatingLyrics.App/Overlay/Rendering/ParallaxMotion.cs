using System.Windows;
using System.Windows.Media.Media3D;
using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Placement;

namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// Per-line mouse parallax state: turns the cursor position into a target pose,
/// follows it with the exponential smoothing of
/// <see cref="PerspectiveLayout.SmoothPose"/> (about 140 ms time constant, no
/// overshoot) and supplies the plane-to-window matrix the compositor must use
/// this frame. Once the pose is converged onto the target (within
/// <see cref="PerspectiveLayout.ConvergenceToleranceDegrees"/> on both yaw and
/// pitch) it snaps exactly to the target once and then stops asking for frames,
/// so a stationary cursor lets the 16 ms frame clock fall back to the slow
/// cursor poll.
/// </summary>
internal sealed class ParallaxMotion
{
    private const double AngleEpsilon = 1e-6;

    private readonly LineLayoutPlan _plan;
    private readonly PerspectivePose _basePose;
    private readonly double _yawMax;
    private readonly double _pitchMax;
    private readonly double _mouseDeltaRatio;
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
        _mouseDeltaRatio = Math.Clamp(animation.PerspectiveParallaxAmount, 0, 1);
        _visibleRect = plan.VisibleRectDip;
        Active = animation.PerspectiveParallax
            && _mouseDeltaRatio > 0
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
    /// True while the rendered pose has not converged onto the cursor target,
    /// i.e. while this line needs another frame even if nothing else animates.
    /// A stationary cursor inside the influence zone leaves this false, so the
    /// 60 ms poll neither invalidates the surface nor wakes the frame clock.
    /// </summary>
    public bool NeedsFrame => Active && !PerspectiveLayout.IsConverged(_current, _target);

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
            _visibleRect.Height,
            _mouseDeltaRatio);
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
    /// Drops the cursor influence: the target falls back to the base pose
    /// while the rendered pose keeps smoothing towards it. Unlike
    /// <see cref="Reset"/>, which snaps both, this lets a line whose cursor
    /// left the valid area (or could not be read) glide back to rest instead
    /// of holding a stale tilt. Returns true when the target changed.
    /// </summary>
    public bool ClearCursor()
    {
        if (!Active || SamePose(_target, _basePose))
        {
            return false;
        }

        _target = _basePose;
        return true;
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
    /// Moves the rendered pose one frame step towards the target and refreshes
    /// the matrix. <paramref name="deltaSeconds"/> is clamped to
    /// <see cref="LineAnimationTimeline.MaxFrameStepSeconds"/> (mirroring the
    /// timeline's stall cap) so a late frame never jumps the pose. On the step
    /// that reaches convergence the pose snaps exactly to the target and the
    /// matrix is published one last time, guaranteeing the resting frame is
    /// presented. Returns true when the rendered pose changed, so the caller
    /// knows the surface must be re-composited even if nothing else animates.
    /// </summary>
    public bool Advance(double deltaSeconds)
    {
        if (!NeedsFrame)
        {
            return false;
        }

        var step = double.IsNaN(deltaSeconds) || deltaSeconds < 0
            ? 0
            : Math.Min(deltaSeconds, LineAnimationTimeline.MaxFrameStepSeconds);
        var next = PerspectiveLayout.SmoothPose(_current, _target, step);
        if (PerspectiveLayout.IsConverged(next, _target))
        {
            // Settle exactly on the target so the resting pose carries no
            // sub-threshold residual and matches the layout matrix at rest.
            next = _target;
        }

        if (SamePose(next, _current))
        {
            return false;
        }

        _current = next;
        PlaneToWindow = PerspectiveProjection.BuildPlaneToWindow(_plan, _current);
        return true;
    }

    private static bool SamePose(PerspectivePose left, PerspectivePose right) =>
        Math.Abs(left.YawDegrees - right.YawDegrees) < AngleEpsilon
        && Math.Abs(left.PitchDegrees - right.PitchDegrees) < AngleEpsilon
        && Math.Abs(left.RollDegrees - right.RollDegrees) < AngleEpsilon
        && Math.Abs(left.PerspectiveStrength - right.PerspectiveStrength) < AngleEpsilon;
}
