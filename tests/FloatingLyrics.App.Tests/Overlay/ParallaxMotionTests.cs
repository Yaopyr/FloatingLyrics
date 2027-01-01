using System.Windows;
using System.Windows.Media.Media3D;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Placement;

namespace FloatingLyrics.App.Tests.Overlay;

/// <summary>
/// Covers the per-line mouse parallax state that sits between the cursor
/// sample and the compositor: physical-pixel conversion with the line's own
/// monitor DPI, independence of lines, and the per-frame matrix hand-off.
/// </summary>
public class ParallaxMotionTests
{
    private const double YawMax = 30;
    private const double PitchMax = 20;
    private const double Strength = 0.6;

    [Fact]
    public void CursorAtTheVisibleRectCentre_LeavesThePoseAtTheBase()
    {
        // 150% monitor: the surface sits at physical (2000, 300), the content
        // border (the window padding) is 180 px, and the visible rect in
        // content DIPs is (50, 30, 100, 40).
        var plan = CreatePlan(new Rect(50, 30, 100, 40));
        var motion = new ParallaxMotion(plan, CreateAnimation());
        var anchor = new PixelRect(2000, 300, 1200, 600);

        var centreX = anchor.X + 180 + (50 + 50) * 1.5;
        var centreY = anchor.Y + 180 + (30 + 20) * 1.5;
        motion.SetCursorPixels(centreX, centreY, anchor, 180, 180, dpiScale: 1.5);

        Assert.False(motion.NeedsFrame);
        Assert.Equal(PerspectiveLayout.RestPose(Strength), motion.Target);
        AssertSameMatrix(plan.PlaneToWindow, motion.PlaneToWindow);
    }

    [Fact]
    public void CursorOffset_UsesTheLineMonitorDpi()
    {
        var plan = CreatePlan(new Rect(50, 30, 100, 40));
        var motion = new ParallaxMotion(plan, CreateAnimation());
        var anchor = new PixelRect(2000, 300, 1200, 600);

        // A quarter of the visible width right of its centre, in physical
        // pixels at 150%: 25 DIP * 1.5 = 37.5 px -> normalised 0.5. Reading the
        // same physical offset as DIPs would saturate at 1 instead.
        var x = anchor.X + 180 + (50 + 50 + 25) * 1.5;
        var y = anchor.Y + 180 + (30 + 20) * 1.5;
        motion.SetCursorPixels(x, y, anchor, 180, 180, dpiScale: 1.5);

        Assert.True(motion.NeedsFrame);
        Assert.Equal(YawMax * 0.3 * 0.5, motion.Target.YawDegrees, 9);
        Assert.Equal(0, motion.Target.PitchDegrees, 9);
        Assert.Equal(Strength, motion.Target.PerspectiveStrength, 9);
    }

    [Theory]
    [InlineData(0.1)]
    [InlineData(1.0)]
    public void Target_UsesTheConfiguredParallaxAmount(double amount)
    {
        var plan = CreatePlan(new Rect(50, 30, 100, 40));
        var motion = new ParallaxMotion(plan, CreateAnimation(perspectiveParallaxAmount: amount));
        var anchor = new PixelRect(0, 0, 1200, 600);

        motion.SetCursorPixels(anchor.X + 120 + 150, anchor.Y + 120 + 50, anchor, 120, 120, dpiScale: 1.0);

        Assert.True(motion.NeedsFrame);
        Assert.Equal(YawMax * amount, motion.Target.YawDegrees, 9);
        Assert.Equal(0, motion.Target.PitchDegrees, 9);
        Assert.Equal(Strength, motion.Target.PerspectiveStrength, 9);
    }

    [Fact]
    public void CursorFarAway_DoesNotTiltTheLine()
    {
        // Line on a 150% monitor starting at physical x = 2000; the cursor sits
        // on the 100% monitor far to its left. The distance is measured in
        // physical pixels and converted with the line's DPI, so the cursor is
        // well outside the line's recognition circle (radius 50 DIP).
        var plan = CreatePlan(new Rect(50, 30, 100, 40));
        var motion = new ParallaxMotion(plan, CreateAnimation());
        var anchor = new PixelRect(2000, 300, 1200, 600);

        motion.SetCursorPixels(anchor.X - 600, anchor.Y + 300, anchor, 180, 180, dpiScale: 1.5);

        Assert.False(motion.NeedsFrame);
        Assert.Equal(PerspectiveLayout.RestPose(Strength), motion.Target);
        AssertSameMatrix(plan.PlaneToWindow, motion.PlaneToWindow);
    }

    [Fact]
    public void SeveralLines_RespondIndependentlyToTheSameCursor()
    {
        // Three lines on the same 150% monitor, only their visible rects differ:
        // each line only recognises the cursor inside its own circle (diameter =
        // visible width = 100 DIP, centred on the rect).
        var anchor = new PixelRect(2000, 300, 1600, 600);
        var near = new ParallaxMotion(CreatePlan(new Rect(50, 30, 100, 40)), CreateAnimation());
        var neighbour = new ParallaxMotion(CreatePlan(new Rect(200, 30, 100, 40)), CreateAnimation());
        var far = new ParallaxMotion(CreatePlan(new Rect(400, 30, 100, 40)), CreateAnimation());

        var cursorX = anchor.X + 180 + (50 + 100) * 1.5;
        var cursorY = anchor.Y + 180 + (30 + 20) * 1.5;
        foreach (var motion in new[] { near, neighbour, far })
        {
            motion.SetCursorPixels(cursorX, cursorY, anchor, 180, 180, dpiScale: 1.5);
        }

        // The line under the cursor, on its circle edge, reaches its full increment.
        Assert.Equal(YawMax * 0.3, near.Target.YawDegrees, 9);
        Assert.Equal(0, near.Target.PitchDegrees, 9);

        // The neighbour 50 DIP to the right starts its circle 50 DIP further
        // away: the cursor is outside it, so it stays flat. There is no feather
        // band beyond the circle.
        Assert.Equal(PerspectiveLayout.RestPose(Strength), neighbour.Target);
        Assert.False(neighbour.NeedsFrame);

        // The line far away is not affected at all.
        Assert.Equal(PerspectiveLayout.RestPose(Strength), far.Target);
        Assert.False(far.NeedsFrame);
    }

    [Fact]
    public void Advance_StepsExponentiallyTowardsTheTargetWithoutOvershoot()
    {
        var plan = CreatePlan(new Rect(50, 30, 100, 40));
        var motion = new ParallaxMotion(plan, CreateAnimation());
        var anchor = new PixelRect(0, 0, 1200, 600);

        // Cursor on the right edge of the visible rect: the full increment.
        motion.SetCursorPixels(anchor.X + 120 + 150, anchor.Y + 120 + 50, anchor, 120, 120, dpiScale: 1.0);
        Assert.True(motion.NeedsFrame);
        Assert.Equal(YawMax * 0.3, motion.Target.YawDegrees, 9);

        var previous = 0.0;
        var frames = 0;
        var matrixMoved = false;
        while (motion.NeedsFrame && frames < 500)
        {
            var yawBefore = motion.Current.YawDegrees;
            Assert.True(motion.Advance(Frame));
            frames++;

            // Strictly closer to the target every frame, never past it.
            Assert.InRange(motion.Current.YawDegrees, previous, YawMax * 0.3);
            Assert.True(motion.Current.YawDegrees > yawBefore, $"Frame {frames} must make progress.");
            Assert.True(motion.Current.YawDegrees > previous);
            Assert.Equal(0, motion.Current.PitchDegrees, 9);
            Assert.Equal(0, motion.Current.RollDegrees, 9);
            Assert.Equal(Strength, motion.Current.PerspectiveStrength, 9);
            previous = motion.Current.YawDegrees;
            matrixMoved |= !MatrixClose(plan.PlaneToWindow, motion.PlaneToWindow);
        }

        // Full amplitude (9 deg at 30%) settles below the 0.05 deg threshold in
        // about tau * ln(9 / 0.05) = 0.73 s, i.e. about 46 frames at 16 ms.
        Assert.InRange(frames, 30, 57);

        // The converging frame snaps exactly onto the target and publishes the
        // matching matrix; afterwards the line asks for no more frames.
        Assert.Equal(motion.Target, motion.Current);
        Assert.True(matrixMoved, "The tilted frames must publish new matrices.");
        AssertSameMatrix(PerspectiveProjection.BuildPlaneToWindow(plan, motion.Target), motion.PlaneToWindow);
        Assert.False(motion.NeedsFrame);
        Assert.False(motion.Advance(Frame));
    }

    [Fact]
    public void Advance_ClampsAStalledFrameStepToSixtyMilliseconds()
    {
        var plan = CreatePlan(new Rect(50, 30, 100, 40));
        var anchor = new PixelRect(0, 0, 1200, 600);
        var capped = new ParallaxMotion(plan, CreateAnimation());
        var stalled = new ParallaxMotion(plan, CreateAnimation());
        foreach (var motion in new[] { capped, stalled })
        {
            motion.SetCursorPixels(anchor.X + 120 + 150, anchor.Y + 120 + 50, anchor, 120, 120, dpiScale: 1.0);
        }

        Assert.Equal(0.06, LineAnimationTimeline.MaxFrameStepSeconds, 12);
        Assert.True(capped.Advance(LineAnimationTimeline.MaxFrameStepSeconds));
        Assert.True(stalled.Advance(30));

        // The long frame is integrated as a single 60 ms step, so it neither
        // jumps to the target nor overshoots it.
        Assert.Equal(capped.Current, stalled.Current);
        Assert.InRange(stalled.Current.YawDegrees, 0.01, YawMax * 0.25);
        Assert.True(stalled.NeedsFrame);
    }

    [Fact]
    public void Advance_WithZeroDelta_DrawsNothing()
    {
        var plan = CreatePlan(new Rect(50, 30, 100, 40));
        var motion = new ParallaxMotion(plan, CreateAnimation());
        var anchor = new PixelRect(0, 0, 1200, 600);

        motion.SetCursorPixels(anchor.X + 120 + 150, anchor.Y + 120 + 50, anchor, 120, 120, dpiScale: 1.0);
        Assert.False(motion.Advance(0));
        Assert.False(motion.Advance(-1));

        Assert.Equal(PerspectiveLayout.RestPose(Strength), motion.Current);
        AssertSameMatrix(plan.PlaneToWindow, motion.PlaneToWindow);
        Assert.True(motion.NeedsFrame);
    }

    [Fact]
    public void CursorLeavingTheRadius_SmoothsBackToTheFlatBasePose()
    {
        var plan = CreatePlan(new Rect(50, 30, 100, 40));
        var motion = new ParallaxMotion(plan, CreateAnimation());
        var anchor = new PixelRect(0, 0, 1200, 600);

        motion.SetCursorPixels(anchor.X + 120 + 150, anchor.Y + 120 + 50, anchor, 120, 120, dpiScale: 1.0);
        DriveToConvergence(motion);
        Assert.Equal(YawMax * 0.3, motion.Current.YawDegrees, 9);

        // Cursor leaves the recognition circle: the target returns to the base
        // pose and the rendered pose follows it smoothly, frame by frame.
        Assert.True(motion.SetCursorPixels(anchor.X - 1000, anchor.Y - 1000, anchor, 120, 120, dpiScale: 1.0));
        Assert.True(motion.NeedsFrame);
        Assert.True(motion.Advance(Frame));
        Assert.InRange(motion.Current.YawDegrees, 0, YawMax * 0.3);
        Assert.True(motion.Current.YawDegrees < YawMax * 0.3, "The pose must not drop to the base in one frame.");
        Assert.True(motion.NeedsFrame);

        DriveToConvergence(motion);
        Assert.Equal(PerspectiveLayout.RestPose(Strength), motion.Current);
        AssertSameMatrix(plan.PlaneToWindow, motion.PlaneToWindow);
        Assert.False(motion.NeedsFrame);
        Assert.False(motion.Advance(Frame));
    }

    [Fact]
    public void StationaryCursorInsideTheZone_AfterConvergence_DoesNotAskForFrames()
    {
        var plan = CreatePlan(new Rect(50, 30, 100, 40));
        var motion = new ParallaxMotion(plan, CreateAnimation());
        var anchor = new PixelRect(0, 0, 1200, 600);
        var cursorX = anchor.X + 120 + 150;
        var cursorY = anchor.Y + 120 + 50;

        motion.SetCursorPixels(cursorX, cursorY, anchor, 120, 120, dpiScale: 1.0);
        DriveToConvergence(motion);
        var settled = motion.PlaneToWindow;
        var settledPose = motion.Current;

        // The 60 ms poll keeps reading the same stationary cursor: the target
        // does not change, so nothing is invalidated and no frame is requested.
        for (var tick = 0; tick < 10; tick++)
        {
            Assert.False(motion.SetCursorPixels(cursorX, cursorY, anchor, 120, 120, dpiScale: 1.0));
            Assert.False(motion.NeedsFrame);
            Assert.False(motion.Advance(0.06));
            Assert.Equal(settledPose, motion.Current);
            AssertSameMatrix(settled, motion.PlaneToWindow);
        }
    }

    [Fact]
    public void CursorMovingToTheOtherSide_WakesUpAndConvergesToTheNewTarget()
    {
        var plan = CreatePlan(new Rect(50, 30, 100, 40));
        var motion = new ParallaxMotion(plan, CreateAnimation());
        var anchor = new PixelRect(0, 0, 1200, 600);

        motion.SetCursorPixels(anchor.X + 120 + 150, anchor.Y + 120 + 50, anchor, 120, 120, dpiScale: 1.0);
        DriveToConvergence(motion);
        Assert.Equal(YawMax * 0.3, motion.Current.YawDegrees, 9);

        // Left edge of the visible rect: x = 120 + 50 (the rect starts at 50).
        Assert.True(motion.SetCursorPixels(anchor.X + 120 + 50, anchor.Y + 120 + 50, anchor, 120, 120, dpiScale: 1.0));
        Assert.True(motion.NeedsFrame);
        Assert.Equal(-YawMax * 0.3, motion.Target.YawDegrees, 9);

        var previous = motion.Current.YawDegrees;
        while (motion.NeedsFrame)
        {
            Assert.True(motion.Advance(Frame));
            Assert.InRange(motion.Current.YawDegrees, -YawMax * 0.3, previous);
            Assert.True(motion.Current.YawDegrees < previous);
            previous = motion.Current.YawDegrees;
        }

        Assert.Equal(motion.Target, motion.Current);
        Assert.Equal(-YawMax * 0.3, motion.Current.YawDegrees, 9);
        AssertSameMatrix(PerspectiveProjection.BuildPlaneToWindow(plan, motion.Target), motion.PlaneToWindow);
    }

    [Fact]
    public void ClearCursor_SmoothsBackToTheBasePoseWithoutSnapping()
    {
        var plan = CreatePlan(new Rect(50, 30, 100, 40));
        var motion = new ParallaxMotion(plan, CreateAnimation());
        motion.SetCursor(150, 50);
        Assert.True(motion.NeedsFrame);
        motion.Advance(0.06);
        var tilted = motion.Current;
        Assert.True(tilted.YawDegrees > 0);

        Assert.True(motion.ClearCursor());
        Assert.False(motion.ClearCursor());
        Assert.Equal(PerspectiveLayout.RestPose(Strength), motion.Target);
        Assert.Equal(tilted, motion.Current);

        while (motion.Advance(0.06))
        {
        }

        Assert.Equal(PerspectiveLayout.RestPose(Strength), motion.Current);
        AssertSameMatrix(plan.PlaneToWindow, motion.PlaneToWindow);
    }

    [Fact]
    public void Reset_DropsTheTiltBackToTheBasePose()
    {
        var plan = CreatePlan(new Rect(50, 30, 100, 40));
        var motion = new ParallaxMotion(plan, CreateAnimation());
        var anchor = new PixelRect(0, 0, 1200, 600);

        motion.SetCursorPixels(anchor.X + 120 + 150, anchor.Y + 120 + 50, anchor, 120, 120, dpiScale: 1.0);
        DriveToConvergence(motion);
        Assert.NotEqual(PerspectiveLayout.RestPose(Strength), motion.Current);

        // Reset also works from mid-convergence: no tilt may survive.
        motion.SetCursorPixels(anchor.X - 1000, anchor.Y - 1000, anchor, 120, 120, dpiScale: 1.0);
        Assert.True(motion.Advance(Frame));
        motion.Reset();

        Assert.Equal(PerspectiveLayout.RestPose(Strength), motion.Current);
        Assert.Equal(PerspectiveLayout.RestPose(Strength), motion.Target);
        Assert.False(motion.NeedsFrame);
        AssertSameMatrix(plan.PlaneToWindow, motion.PlaneToWindow);
    }

    [Fact]
    public void DualSwitch_KeepsTheRandomBasePoseAndCursorAddsOnlyYawAndPitch()
    {
        var basePose = new PerspectivePose(12, -7, 5, 0.42);
        var plan = CreatePlan(new Rect(50, 30, 100, 40), basePose);
        var motion = new ParallaxMotion(
            plan,
            CreateAnimation(perspectiveParallax: true, perspective3D: true));
        var anchor = new PixelRect(0, 0, 1200, 600);

        Assert.True(motion.Active);
        Assert.Equal(basePose, motion.Current);
        Assert.Equal(basePose, motion.Target);
        AssertSameMatrix(plan.PlaneToWindow, motion.PlaneToWindow);

        // Cursor on the circle edge: yaw adds +9 (30% of the 30 limit), pitch
        // stays at the random -7, roll stays at 5 and the random strength
        // (configured 0.6 * random t = 0.42) is never touched by the mouse.
        motion.SetCursorPixels(anchor.X + 120 + 150, anchor.Y + 120 + 50, anchor, 120, 120, 1.0);
        Assert.Equal(12 + YawMax * 0.3, motion.Target.YawDegrees, 9);
        Assert.Equal(-7, motion.Target.PitchDegrees, 9);
        Assert.Equal(5, motion.Target.RollDegrees, 9);
        Assert.Equal(0.42, motion.Target.PerspectiveStrength, 9);
        Assert.True(motion.NeedsFrame);

        DriveToConvergence(motion);
        Assert.Equal(motion.Target, motion.Current);
        Assert.Equal(12 + YawMax * 0.3, motion.Current.YawDegrees, 9);
        Assert.Equal(-7, motion.Current.PitchDegrees, 9);
        Assert.Equal(5, motion.Current.RollDegrees, 9);
        Assert.Equal(0.42, motion.Current.PerspectiveStrength, 9);
        AssertSameMatrix(
            PerspectiveProjection.BuildPlaneToWindow(plan, motion.Current),
            motion.PlaneToWindow);
        Assert.False(motion.NeedsFrame);
    }

    [Fact]
    public void DualSwitch_CursorLeavingTheRadius_ReturnsSmoothlyToTheRandomBasePose()
    {
        var basePose = new PerspectivePose(12, -7, 5, 0.42);
        var plan = CreatePlan(new Rect(50, 30, 100, 40), basePose);
        var motion = new ParallaxMotion(
            plan,
            CreateAnimation(perspectiveParallax: true, perspective3D: true));
        var anchor = new PixelRect(0, 0, 1200, 600);

        motion.SetCursorPixels(anchor.X + 120 + 150, anchor.Y + 120 + 50, anchor, 120, 120, 1.0);
        DriveToConvergence(motion);
        Assert.Equal(12 + YawMax * 0.3, motion.Current.YawDegrees, 9);

        // Cursor leaves the recognition circle: the target is this line's random
        // base pose, never the flat zero pose, and the pose follows it smoothly.
        Assert.True(motion.SetCursorPixels(anchor.X - 1000, anchor.Y - 1000, anchor, 120, 120, 1.0));
        Assert.Equal(basePose, motion.Target);
        Assert.True(motion.NeedsFrame);

        var yawBefore = motion.Current.YawDegrees;
        Assert.True(motion.Advance(Frame));
        Assert.True(
            motion.Current.YawDegrees < yawBefore,
            "The pose must not hold the tilted angle after the cursor leaves.");
        Assert.True(
            motion.Current.YawDegrees > basePose.YawDegrees,
            "The pose must not snap straight back to the base pose.");
        Assert.Equal(basePose.PitchDegrees, motion.Current.PitchDegrees, 9);
        Assert.Equal(basePose.RollDegrees, motion.Current.RollDegrees, 9);
        Assert.Equal(basePose.PerspectiveStrength, motion.Current.PerspectiveStrength, 9);

        DriveToConvergence(motion);
        Assert.Equal(basePose, motion.Current);
        Assert.Equal(basePose, motion.Target);
        Assert.False(motion.NeedsFrame);
        Assert.False(motion.Advance(Frame));
        AssertSameMatrix(plan.PlaneToWindow, motion.PlaneToWindow);
        AssertSameMatrix(
            PerspectiveProjection.BuildPlaneToWindow(plan, basePose),
            motion.PlaneToWindow);
    }

    [Fact]
    public void DualSwitch_BaseAtTheSliderLimit_RespondsInAllFourDirections()
    {
        var basePose = new PerspectivePose(YawMax, -PitchMax, 5, 0.42);
        var plan = CreatePlan(new Rect(50, 30, 100, 40), basePose);
        var anchor = new PixelRect(0, 0, 1200, 600);
        const double left = 50;
        const double top = 30;
        const double width = 100;
        const double height = 40;

        PerspectivePose TargetFor(double localX, double localY)
        {
            var motion = new ParallaxMotion(
                plan,
                CreateAnimation(perspectiveParallax: true, perspective3D: true));
            motion.SetCursorPixels(anchor.X + 120 + localX, anchor.Y + 120 + localY, anchor, 120, 120, 1.0);
            return motion.Target;
        }

        var right = TargetFor(left + width, top + height / 2);
        var leftEdge = TargetFor(left, top + height / 2);
        var below = TargetFor(left + width / 2, top + height);
        var above = TargetFor(left + width / 2, top);

        // Random yaw at +30 (the slider limit) still moves both ways: +9 to
        // 1.3x the limit (39) on the right, -9 down to 0.7x (21) on the left.
        Assert.Equal(YawMax * 1.3, right.YawDegrees, 9);
        Assert.Equal(YawMax * 0.7, leftEdge.YawDegrees, 9);
        Assert.Equal(basePose.PitchDegrees, right.PitchDegrees, 9);
        Assert.Equal(basePose.PitchDegrees, leftEdge.PitchDegrees, 9);

        // Random pitch is always negative (-20): above lifts it to -0.7x (-14),
        // below pushes it to -1.3x (-26).
        Assert.Equal(-PitchMax * 0.7, above.PitchDegrees, 9);
        Assert.Equal(-PitchMax * 1.3, below.PitchDegrees, 9);
        Assert.Equal(basePose.YawDegrees, above.YawDegrees, 9);
        Assert.Equal(basePose.YawDegrees, below.YawDegrees, 9);

        foreach (var target in new[] { right, leftEdge, above, below })
        {
            Assert.Equal(basePose.RollDegrees, target.RollDegrees, 9);
            Assert.Equal(basePose.PerspectiveStrength, target.PerspectiveStrength, 9);
            Assert.InRange(target.YawDegrees, -YawMax * 1.3 - 1e-9, YawMax * 1.3 + 1e-9);
            Assert.InRange(target.PitchDegrees, -PitchMax * 1.3 - 1e-9, PitchMax * 1.3 + 1e-9);
        }
    }

    [Fact]
    public void DualSwitch_Reset_DropsTheTiltBackToTheRandomBasePose()
    {
        var basePose = new PerspectivePose(12, -7, 5, 0.42);
        var plan = CreatePlan(new Rect(50, 30, 100, 40), basePose);
        var motion = new ParallaxMotion(
            plan,
            CreateAnimation(perspectiveParallax: true, perspective3D: true));
        var anchor = new PixelRect(0, 0, 1200, 600);

        motion.SetCursorPixels(anchor.X + 120 + 150, anchor.Y + 120 + 50, anchor, 120, 120, 1.0);
        DriveToConvergence(motion);
        Assert.NotEqual(basePose, motion.Current);

        motion.Reset();

        Assert.Equal(basePose, motion.Current);
        Assert.Equal(basePose, motion.Target);
        Assert.False(motion.NeedsFrame);
        AssertSameMatrix(plan.PlaneToWindow, motion.PlaneToWindow);
        AssertSameMatrix(
            PerspectiveProjection.BuildPlaneToWindow(plan, basePose),
            motion.PlaneToWindow);
    }

    [Fact]
    public void Random3DOnly_LeavesTheRandomPoseUntouchedByTheCursor()
    {
        var basePose = new PerspectivePose(12, -7, 5, 0.42);
        var plan = CreatePlan(new Rect(50, 30, 100, 40), basePose);
        var motion = new ParallaxMotion(
            plan,
            CreateAnimation(perspectiveParallax: false, perspective3D: true));
        var anchor = new PixelRect(0, 0, 1200, 600);

        Assert.False(motion.Active);
        Assert.Equal(basePose, motion.Current);
        Assert.False(motion.SetCursorPixels(anchor.X + 120 + 150, anchor.Y + 120 + 50, anchor, 120, 120, 1.0));
        Assert.False(motion.NeedsFrame);
        Assert.False(motion.Advance(Frame));
        Assert.Equal(basePose, motion.Current);
        AssertSameMatrix(plan.PlaneToWindow, motion.PlaneToWindow);
        AssertSameMatrix(
            PerspectiveProjection.BuildPlaneToWindow(plan, basePose),
            motion.PlaneToWindow);
    }

    [Fact]
    public void BothSwitchesOff_PlanStaysFlatAndIgnoresTheCursor()
    {
        var plan = CreatePlan(new Rect(0, 0, 0, 0), perspectiveEnabled: false);
        var motion = new ParallaxMotion(
            plan,
            CreateAnimation(perspectiveParallax: false, perspective3D: false));
        var anchor = new PixelRect(0, 0, 1200, 600);

        Assert.False(motion.Active);
        Assert.Equal(default(PerspectivePose), motion.Current);
        Assert.Equal(default(PerspectivePose), motion.Target);
        Assert.False(motion.SetCursorPixels(anchor.X + 120 + 150, anchor.Y + 120 + 50, anchor, 120, 120, 1.0));
        Assert.False(motion.NeedsFrame);
        Assert.False(motion.Advance(Frame));
        AssertSameMatrix(Matrix3D.Identity, motion.PlaneToWindow);
    }

    [Fact]
    public void MotionWithoutTheParallaxSwitch_IgnoresTheCursor()
    {
        var plan = CreatePlan(new Rect(50, 30, 100, 40));
        var motion = new ParallaxMotion(plan, CreateAnimation(perspectiveParallax: false));
        var anchor = new PixelRect(0, 0, 1200, 600);

        Assert.False(motion.Active);
        Assert.False(motion.SetCursorPixels(anchor.X + 120 + 150, anchor.Y + 120 + 50, anchor, 120, 120, 1.0));
        Assert.False(motion.NeedsFrame);
        Assert.False(motion.Advance(Frame));
        AssertSameMatrix(plan.PlaneToWindow, motion.PlaneToWindow);
    }

    private const double Frame = 0.016;

    private static int DriveToConvergence(ParallaxMotion motion, double deltaSeconds = Frame)
    {
        var frames = 0;
        while (motion.NeedsFrame)
        {
            Assert.True(motion.Advance(deltaSeconds), $"Frame {frames} must advance the pose.");
            frames++;
            Assert.True(frames < 500, "The pose must converge within 500 frames.");
        }

        return frames;
    }

    private static LineLayoutPlan CreatePlan(
        Rect visibleRect,
        PerspectivePose? basePose = null,
        bool perspectiveEnabled = true)
    {
        var plan = new LineLayoutPlan(
            [],
            null,
            0,
            0,
            0,
            100,
            40,
            200,
            160,
            70,
            60,
            2,
            Matrix3D.Identity,
            new Size(200, 160),
            PerspectiveEnabled: perspectiveEnabled,
            BasePose: perspectiveEnabled ? basePose ?? PerspectiveLayout.RestPose(Strength) : default,
            PivotX: 30,
            PivotY: 12,
            ViewOffsetX: 4,
            ViewOffsetY: 4,
            VisibleRectDip: perspectiveEnabled ? visibleRect : default);

        // The layout matrix of a plan is its base-pose projection.
        return plan with { PlaneToWindow = PerspectiveProjection.BuildPlaneToWindow(plan, plan.BasePose) };
    }

    private static AnimationSettings CreateAnimation(
        bool perspectiveParallax = true,
        bool perspective3D = false,
        double perspectiveParallaxAmount = 0.3) => new(
        Elastic: true,
        Rotate: false,
        FlyIn: true,
        Speed: 1,
        JitterPixels: 0,
        JitterDegrees: 0,
        FadeOutMs: 200,
        Perspective3D: perspective3D,
        PerspectiveYawMax: YawMax,
        PerspectivePitchMax: PitchMax,
        PerspectiveRollMax: 15,
        PerspectiveStrength: Strength,
        FloatAmplitude: 0,
        FloatSpeed: 1,
        ShakeAmplitude: 0,
        Mode: MotionMode.WholeLine,
        Exit: ExitEffect.Fade,
        GlitchBurstEffects: [],
        GlitchPersistentEffects: [],
        GlitchIntensity: 0.5,
        GlitchIntervalSeconds: 7,
        PerspectiveParallax: perspectiveParallax,
        PerspectiveParallaxAmount: perspectiveParallaxAmount);

    private static bool MatrixClose(Matrix3D left, Matrix3D right) =>
        Math.Abs(left.M11 - right.M11) < 1e-9
        && Math.Abs(left.M12 - right.M12) < 1e-9
        && Math.Abs(left.M13 - right.M13) < 1e-9
        && Math.Abs(left.M21 - right.M21) < 1e-9
        && Math.Abs(left.M22 - right.M22) < 1e-9
        && Math.Abs(left.M23 - right.M23) < 1e-9
        && Math.Abs(left.M31 - right.M31) < 1e-9
        && Math.Abs(left.M32 - right.M32) < 1e-9
        && Math.Abs(left.M33 - right.M33) < 1e-9
        && Math.Abs(left.M34 - right.M34) < 1e-9
        && Math.Abs(left.OffsetX - right.OffsetX) < 1e-9
        && Math.Abs(left.OffsetY - right.OffsetY) < 1e-9
        && Math.Abs(left.OffsetZ - right.OffsetZ) < 1e-9
        && Math.Abs(left.M44 - right.M44) < 1e-9;

    private static void AssertSameMatrix(Matrix3D expected, Matrix3D actual)
    {
        Assert.True(MatrixClose(expected, actual), $"Expected {expected}, got {actual}.");
    }
}
