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
        Assert.Equal(YawMax * 0.5 * 0.5, motion.Target.YawDegrees, 9);
        Assert.Equal(0, motion.Target.PitchDegrees, 9);
        Assert.Equal(Strength, motion.Target.PerspectiveStrength, 9);
    }

    [Fact]
    public void CursorFarAway_DoesNotTiltTheLine()
    {
        // Line on a 150% monitor starting at physical x = 2000; the cursor sits
        // on the 100% monitor far to its left. The distance is measured in
        // physical pixels and converted with the line's DPI, so the cursor is
        // well outside the 160 DIP influence radius.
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
        // the cursor sits on the right edge of the first one.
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

        // The line under the cursor reaches its full increment.
        Assert.Equal(YawMax * 0.5, near.Target.YawDegrees, 9);
        Assert.Equal(0, near.Target.PitchDegrees, 9);

        // The neighbour 50 DIP to the left of the cursor edge still reacts, but
        // less: the influence fades outside the rect and its direction flips.
        Assert.InRange(neighbour.Target.YawDegrees, -YawMax * 0.5, -YawMax * 0.15);
        Assert.Equal(0, neighbour.Target.PitchDegrees, 9);

        // The line more than the 160 DIP radius away is not affected at all.
        Assert.Equal(PerspectiveLayout.RestPose(Strength), far.Target);
        Assert.False(far.NeedsFrame);
    }

    [Fact]
    public void Advance_PublishesTheFrameMatrixAndOnlyReportsRealMoves()
    {
        var plan = CreatePlan(new Rect(50, 30, 100, 40));
        var motion = new ParallaxMotion(plan, CreateAnimation());
        var anchor = new PixelRect(0, 0, 1200, 600);

        Assert.False(motion.Advance());
        Assert.False(motion.NeedsFrame);
        AssertSameMatrix(plan.PlaneToWindow, motion.PlaneToWindow);

        // Cursor on the right edge of the visible rect.
        motion.SetCursorPixels(anchor.X + 120 + 150, anchor.Y + 120 + 50, anchor, 120, 120, dpiScale: 1.0);
        Assert.True(motion.NeedsFrame);
        Assert.True(motion.Advance());
        Assert.False(motion.NeedsFrame);
        Assert.False(motion.Advance());

        Assert.Equal(YawMax * 0.5, motion.Current.YawDegrees, 9);
        Assert.False(MatrixClose(plan.PlaneToWindow, motion.PlaneToWindow), "The tilted frame must publish a new matrix.");
    }

    [Fact]
    public void CursorLeavingTheRadius_ReturnsToTheFlatBasePoseImmediately()
    {
        var plan = CreatePlan(new Rect(50, 30, 100, 40));
        var motion = new ParallaxMotion(plan, CreateAnimation());
        var anchor = new PixelRect(0, 0, 1200, 600);

        motion.SetCursorPixels(anchor.X + 120 + 150, anchor.Y + 120 + 50, anchor, 120, 120, dpiScale: 1.0);
        Assert.True(motion.Advance());
        Assert.Equal(YawMax * 0.5, motion.Current.YawDegrees, 9);

        motion.SetCursorPixels(anchor.X - 1000, anchor.Y - 1000, anchor, 120, 120, dpiScale: 1.0);
        Assert.True(motion.NeedsFrame);
        Assert.True(motion.Advance());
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
        Assert.True(motion.Advance());
        Assert.NotEqual(PerspectiveLayout.RestPose(Strength), motion.Current);

        motion.Reset();

        Assert.Equal(PerspectiveLayout.RestPose(Strength), motion.Current);
        Assert.Equal(PerspectiveLayout.RestPose(Strength), motion.Target);
        Assert.False(motion.NeedsFrame);
        AssertSameMatrix(plan.PlaneToWindow, motion.PlaneToWindow);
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
        Assert.False(motion.Advance());
        AssertSameMatrix(plan.PlaneToWindow, motion.PlaneToWindow);
    }

    private static LineLayoutPlan CreatePlan(Rect visibleRect)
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
            PerspectiveEnabled: true,
            BasePose: PerspectiveLayout.RestPose(Strength),
            PivotX: 30,
            PivotY: 12,
            ViewOffsetX: 4,
            ViewOffsetY: 4,
            VisibleRectDip: visibleRect);

        // The layout matrix of a plan is its base-pose projection.
        return plan with { PlaneToWindow = PerspectiveProjection.BuildPlaneToWindow(plan, plan.BasePose) };
    }

    private static AnimationSettings CreateAnimation(bool perspectiveParallax = true) => new(
        Elastic: true,
        Rotate: false,
        FlyIn: true,
        Speed: 1,
        JitterPixels: 0,
        JitterDegrees: 0,
        FadeOutMs: 200,
        Perspective3D: false,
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
        PerspectiveParallax: perspectiveParallax);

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
