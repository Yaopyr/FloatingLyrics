using System.Diagnostics;
using System.Reflection;
using System.Windows;
using FloatingLyrics.App.Cover;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Settings.Stage;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Cover;
using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Materials;
using Xunit.Abstractions;
using Point = System.Windows.Point;

namespace FloatingLyrics.App.Tests.Settings;

/// <summary>
/// Covers the in-window stage renderer: it must produce a visible frame from the
/// real compositor, keep every pixel premultiplied, skip idle frames without
/// touching the buffer, rebuild on configuration changes, and own a separate
/// 4 MB glyph cache instead of borrowing the overlay's.
/// </summary>
public class StageRendererTests
{
    private const int Width = 640;
    private const int Height = 360;
    private const int Stride = Width * 4;

    // The 1:1 stage size used by the colour assertions.
    private const int FullStride = StageRenderer.VirtualWidth * 4;
    private const int FullHeight = StageRenderer.VirtualHeight;

    private static readonly CoverPalette PaletteA = new(
        new CoverColor(0xE8, 0x5D, 0x3A),
        new CoverColor(0x1F, 0xB8, 0xA6),
        new CoverColor(0xD9, 0x4F, 0xE0),
        new CoverColor(0x7A, 0xC9, 0x43),
        new CoverColor(0xE0, 0xC4, 0x3A));

    private static readonly CoverPalette PaletteB = new(
        new CoverColor(0x2F, 0x6F, 0xE0),
        new CoverColor(0xC9, 0xA2, 0x27),
        new CoverColor(0x2B, 0xB6, 0x73),
        new CoverColor(0xE2, 0x3E, 0x8C),
        new CoverColor(0x8E, 0x6B, 0xE8));

    private readonly ITestOutputHelper _output;

    public StageRendererTests(ITestOutputHelper output) => _output = output;

    /// <summary>
    /// Every test passes a no-op log hook so the stage never writes into the
    /// user's real <c>%APPDATA%\FloatingLyrics\logs</c> directory.
    /// </summary>
    private static StageRenderer CreateRenderer(int width = Width, int height = Height) =>
        new(width, height, _ => { });

    /// <summary>
    /// Renderer fed with a test-controlled cursor in virtual stage DIPs, plus
    /// the no-op log hook so nothing lands in the user's log directory.
    /// </summary>
    private static StageRenderer CreateParallaxRenderer(Func<Point?> stageCursor, int width = Width, int height = Height) =>
        new(width, height, _ => { }, stageCursor);

    /// <summary>
    /// One visible line with float/shake off and the mouse parallax switch on;
    /// <paramref name="randomPerspective"/> picks single-on (flat base) or the
    /// dual stack (random base pose).
    /// </summary>
    private static AppConfig CreateParallaxConfig(bool randomPerspective, int visibleLines = 1)
    {
        var config = AppConfig.CreateDefault();
        config.Layout.MaxVisibleLines = visibleLines;
        config.Animation.FloatAmplitude = 0;
        config.Animation.ShakeAmplitude = 0;
        config.Animation.Perspective3D = randomPerspective;
        config.Animation.PerspectiveParallax = true;
        return config;
    }

    // The synthetic line finishes popping and the translation fade well before
    // 5.5 s, and its hold phase runs past 6 s, so at 5.5 s only mouse parallax
    // can still ask for a frame.
    private static readonly TimeSpan HoldPhase = TimeSpan.FromSeconds(5.5);

    private static void SettleRestingFrame(StageRenderer renderer, byte[] buffer, TimeSpan now)
    {
        Assert.True(renderer.RenderFrame(TimeSpan.Zero, 0, buffer, Stride));
        var guard = 0;
        while (renderer.RenderFrame(now, 0, buffer, Stride))
        {
            Assert.True(++guard < 20, "The stage did not settle into its hold phase.");
        }
    }

    private static int ConvergeFrames(StageRenderer renderer, byte[] buffer, TimeSpan now, double deltaSeconds)
    {
        var steps = 0;
        while (steps < 300 && renderer.RenderFrame(now, deltaSeconds, buffer, Stride))
        {
            steps++;
        }

        Assert.True(steps > 0, "Expected at least one frame to move the parallax pose.");
        Assert.True(steps < 300, "The stage did not converge.");
        return steps;
    }

    private static double Separation(Rect first, Rect second)
    {
        var dx = Math.Max(0, Math.Max(first.Left - second.Right, second.Left - first.Right));
        var dy = Math.Max(0, Math.Max(first.Top - second.Bottom, second.Top - first.Bottom));
        return Math.Sqrt(dx * dx + dy * dy);
    }

    [StaFact]
    public void FirstFrame_IsRenderedAndContainsVisiblePixels()
    {
        using var renderer = CreateRenderer();
        renderer.Rebuild(AppConfig.CreateDefault());
        var buffer = new byte[Stride * Height];

        // The stage anchors StartedAt to the first frame; at that instant the
        // not-yet-due glyphs are still hidden. Bootstrap once at Zero, then
        // sample a short tick later so the popped unit leaves its ink in the
        // measured frame.
        renderer.RenderFrame(TimeSpan.Zero, 0, buffer, Stride);
        var rendered = renderer.RenderFrame(TimeSpan.FromMilliseconds(60), 0, buffer, Stride);

        Assert.True(rendered);
        Assert.Contains(EnumerateAlphas(buffer), alpha => alpha > 0);
    }

    [StaFact]
    public void FirstUnitGap_IsOneInterval()
    {
        var config = AppConfig.CreateDefault();
        config.Layout.MaxVisibleLines = 1;

        using var renderer = CreateRenderer();
        renderer.Rebuild(config);
        var buffer = new byte[Stride * Height];

        Assert.True(renderer.RenderFrame(TimeSpan.Zero, 0, buffer, Stride));

        // Unit 0 starts at -120 ms, so unit 1 must be due at 0 ms: after the
        // first frame two units are already popped. A 240 ms first gap would
        // leave only unit 0 popped here.
        Assert.Equal(2, renderer.FirstLinePoppedUnits);
    }

    /// <summary>
    /// Design doc section 8.4 worst case: five lines composited and scaled in one
    /// frame. The test only proves the frame is produced; the measured cost is
    /// written to the test output instead of asserted on (wall-clock assertions
    /// are flaky on a shared runner).
    /// </summary>
    [StaFact]
    public void FiveLines_RenderACompleteFrame()
    {
        var config = AppConfig.CreateDefault();
        config.Layout.MaxVisibleLines = 5;

        using var renderer = CreateRenderer();
        renderer.Rebuild(config);
        var buffer = new byte[Stride * Height];

        // Bootstrap the lines (StartedAt anchors to the first frame), then the
        // measured first frame ticks forward so the popped units have sung ink.
        renderer.RenderFrame(TimeSpan.Zero, 0, buffer, Stride);

        var watch = Stopwatch.StartNew();
        var rendered = renderer.RenderFrame(TimeSpan.FromMilliseconds(60), 0, buffer, Stride);
        watch.Stop();
        var firstFrameMs = watch.Elapsed.TotalMilliseconds;

        Assert.True(rendered);
        Assert.Contains(EnumerateAlphas(buffer), alpha => alpha > 0);

        // The first frame also bakes every glyph and may exceed the budget, so
        // the guard degrades the next frame. The third frame is a warm full
        // five-line composite and is the representative steady-state cost.
        var degraded = new byte[Stride * Height];
        Assert.True(renderer.RenderFrame(TimeSpan.FromMilliseconds(80), 0.016, degraded, Stride));

        var warm = new byte[Stride * Height];
        watch.Restart();
        var renderedWarm = renderer.RenderFrame(TimeSpan.FromMilliseconds(96), 0.016, warm, Stride);
        watch.Stop();

        Assert.True(renderedWarm);
        Assert.Contains(EnumerateAlphas(warm), alpha => alpha > 0);
        _output.WriteLine(
            $"Five-line stage frame at {Width}x{Height}: first {firstFrameMs:F2} ms, warm full {watch.Elapsed.TotalMilliseconds:F2} ms");
    }

    /// <summary>
    /// A style change (font size) must keep the current sample, the already
    /// popped units and the line start time so the animation does not restart.
    /// </summary>
    [StaFact]
    public void RebuildPreservingPlayback_KeepsTheSampleAndPoppedUnits()
    {
        var config = AppConfig.CreateDefault();
        config.Layout.MaxVisibleLines = 1;
        config.Animation.FloatAmplitude = 0;
        config.Animation.ShakeAmplitude = 0;

        using var renderer = CreateRenderer();
        renderer.Rebuild(config);
        var buffer = new byte[Stride * Height];

        Assert.True(renderer.RenderFrame(TimeSpan.Zero, 0, buffer, Stride));
        Assert.True(renderer.RenderFrame(TimeSpan.FromMilliseconds(400), 0, buffer, Stride));

        var popped = renderer.FirstLinePoppedUnits;
        var sample = renderer.FirstLineSampleIndex;
        Assert.True(popped > 2, "The test needs more than the first two units popped.");

        config.Appearance.FontSize = 32;
        renderer.Rebuild(config, preservePlayback: true);

        Assert.Equal(popped, renderer.FirstLinePoppedUnits);
        Assert.Equal(sample, renderer.FirstLineSampleIndex);

        var after = new byte[Stride * Height];
        // The preserve rebuild resets the per-slot start anchor, so bootstrap a
        // fresh frame first, then tick forward for the measured composite.
        renderer.RenderFrame(TimeSpan.FromMilliseconds(420), 0, after, Stride);
        Assert.True(renderer.RenderFrame(TimeSpan.FromMilliseconds(480), 0, after, Stride));
        Assert.Contains(EnumerateAlphas(after), alpha => alpha > 0);
    }

    /// <summary>
    /// Changing the visible-line count changes the slot structure, so the
    /// documented rule falls back to a full restart from the first sample.
    /// </summary>
    [StaFact]
    public void RebuildPreservingPlayback_RestartsWhenTheSlotCountChanges()
    {
        var config = AppConfig.CreateDefault();
        config.Layout.MaxVisibleLines = 1;
        config.Animation.FloatAmplitude = 0;
        config.Animation.ShakeAmplitude = 0;

        using var renderer = CreateRenderer();
        renderer.Rebuild(config);
        var buffer = new byte[Stride * Height];

        Assert.True(renderer.RenderFrame(TimeSpan.Zero, 0, buffer, Stride));
        Assert.True(renderer.RenderFrame(TimeSpan.FromMilliseconds(400), 0, buffer, Stride));
        Assert.True(renderer.FirstLinePoppedUnits > 0);

        config.Layout.MaxVisibleLines = 2;
        renderer.Rebuild(config, preservePlayback: true);

        Assert.Equal(0, renderer.FirstLinePoppedUnits);
        Assert.Equal(0, renderer.FirstLineSampleIndex);
    }

    [StaFact]
    public void EveryPixel_StaysPremultiplied()
    {
        using var renderer = CreateRenderer();
        renderer.Rebuild(AppConfig.CreateDefault());
        var buffer = new byte[Stride * Height];

        Assert.True(renderer.RenderFrame(TimeSpan.Zero, 0, buffer, Stride));

        var violations = 0;
        var firstViolation = -1;
        for (var index = 0; index < buffer.Length; index += 4)
        {
            var alpha = buffer[index + 3];
            if (buffer[index] <= alpha && buffer[index + 1] <= alpha && buffer[index + 2] <= alpha)
            {
                continue;
            }

            violations++;
            if (firstViolation < 0)
            {
                firstViolation = index / 4;
            }
        }

        Assert.True(
            violations == 0,
            $"Expected every pixel to satisfy B/G/R <= A, found {violations} violation(s), first at pixel {firstViolation}.");
    }

    [StaFact]
    public void RepeatedFrame_WithSameTimeAndNoAnimation_WritesNothing()
    {
        // Float and shake keep the timeline active forever, so disable both to
        // reach the idle hold phase the frame budget relies on. One visible line
        // keeps the degraded (budget-guard) frame from leaving a skipped second
        // slot with an unsaved frame version that would trigger an extra repaint.
        var config = AppConfig.CreateDefault();
        config.Layout.MaxVisibleLines = 1;
        config.Animation.FloatAmplitude = 0;
        config.Animation.ShakeAmplitude = 0;

        using var renderer = CreateRenderer();
        renderer.Rebuild(config);
        var buffer = new byte[Stride * Height];

        Assert.True(renderer.RenderFrame(TimeSpan.Zero, 0, buffer, Stride));

        // Jump past the synthetic line End (5 s) so every unit has finished
        // popping and the line rests in its hold phase (before HoldUntil ≈ 6.24 s).
        Assert.True(renderer.RenderFrame(TimeSpan.FromSeconds(5.5), 0, buffer, Stride));
        var snapshot = (byte[])buffer.Clone();

        Assert.False(renderer.RenderFrame(TimeSpan.FromSeconds(5.5), 0, buffer, Stride));
        Assert.Equal(snapshot, buffer);
    }

    [StaFact]
    public void CursorInsideALine_TiltsSmoothlyTowardsItThenStopsAndReturnsFlat()
    {
        var config = CreateParallaxConfig(randomPerspective: false);
        Point? cursor = null;
        using var renderer = CreateParallaxRenderer(() => cursor);
        renderer.Rebuild(config);
        var buffer = new byte[Stride * Height];
        SettleRestingFrame(renderer, buffer, HoldPhase);

        var basePose = renderer.ParallaxPoseOfSlot(0);
        Assert.Equal(0, basePose.YawDegrees, 9);
        Assert.Equal(0, basePose.PitchDegrees, 9);
        var flat = (byte[])buffer.Clone();

        // Cursor inside the recognition circle at 90 % right, vertical centre:
        // normalised (+0.8, 0) with proximity 1.
        var rect = renderer.VisibleRectOfSlot(0);
        cursor = new Point(rect.Left + rect.Width * 0.9, rect.Top + rect.Height * 0.5);

        var expectedYaw = 0.8 * 0.3 * config.Animation.PerspectiveYawMax;
        var expectedPitch = 0.0;

        var steps = 0;
        var previousYaw = basePose.YawDegrees;
        while (steps < 200 && renderer.RenderFrame(HoldPhase, 0.04, buffer, Stride))
        {
            steps++;
            var pose = renderer.ParallaxPoseOfSlot(0);
            Assert.True(pose.YawDegrees >= previousYaw - 1e-9, "Yaw must approach the cursor monotonically.");
            Assert.True(pose.YawDegrees <= expectedYaw + 1e-9, "Yaw must never overshoot the cursor target.");
            previousYaw = pose.YawDegrees;
        }

        Assert.InRange(steps, 1, 199);
        var tiltedPose = renderer.ParallaxPoseOfSlot(0);
        Assert.Equal(expectedYaw, tiltedPose.YawDegrees, 6);
        Assert.Equal(expectedPitch, tiltedPose.PitchDegrees, 6);
        Assert.Equal(0, tiltedPose.RollDegrees, 9);
        Assert.Equal(config.Animation.PerspectiveStrength, tiltedPose.PerspectiveStrength, 9);
        Assert.NotEqual(flat, buffer);

        // Converged onto a stationary cursor: the next frame is not composited
        // and not a single byte of the buffer changes.
        var tilted = (byte[])buffer.Clone();
        Assert.False(renderer.RenderFrame(HoldPhase, 0.04, buffer, Stride));
        Assert.Equal(tilted, buffer);

        // The cursor leaves: the pose smooths back to the flat base and the
        // resting image is identical to the no-cursor baseline again.
        cursor = new Point(-4000, -4000);
        var returnSteps = ConvergeFrames(renderer, buffer, HoldPhase, 0.04);
        Assert.InRange(returnSteps, 1, 199);
        Assert.Equal(0, renderer.ParallaxPoseOfSlot(0).YawDegrees, 6);
        Assert.Equal(0, renderer.ParallaxPoseOfSlot(0).PitchDegrees, 6);
        Assert.Equal(flat, buffer);
        Assert.False(renderer.RenderFrame(HoldPhase, 0.04, buffer, Stride));
    }

    [StaFact]
    public void CursorOutsideTheRecognitionCircle_DoesNotTriggerAFrame()
    {
        var config = CreateParallaxConfig(randomPerspective: false);
        Point? cursor = new Point(-4000, -4000);
        var reads = 0;
        using var renderer = CreateParallaxRenderer(() =>
        {
            reads++;
            return cursor;
        });
        renderer.Rebuild(config);
        var buffer = new byte[Stride * Height];
        SettleRestingFrame(renderer, buffer, HoldPhase);
        var resting = (byte[])buffer.Clone();

        var rect = renderer.VisibleRectOfSlot(0);

        // The recognition circle is centred on the visible rect with diameter =
        // width; any point beyond the right edge of the rect is outside it.
        cursor = new Point(rect.Right + 200, rect.Top + rect.Height / 2);
        var readsBefore = reads;
        Assert.False(renderer.RenderFrame(HoldPhase, 0.04, buffer, Stride));
        Assert.Equal(resting, buffer);
        Assert.True(reads > readsBefore, "The outside cursor must still be sampled to notice it coming closer.");
        Assert.Equal(0, renderer.ParallaxPoseOfSlot(0).YawDegrees, 9);

        // Just outside the circle is still zero: there is no feather band.
        cursor = new Point(rect.Right + 1, rect.Top + rect.Height / 2);
        Assert.False(renderer.RenderFrame(HoldPhase, 0.04, buffer, Stride));
        Assert.Equal(resting, buffer);
        Assert.Equal(0, renderer.ParallaxPoseOfSlot(0).YawDegrees, 9);

        // Inside the circle (on the horizontal centreline, 75 % across) the
        // line reacts immediately.
        cursor = new Point(rect.Left + rect.Width * 0.75, rect.Top + rect.Height / 2);
        Assert.True(renderer.RenderFrame(HoldPhase, 0.04, buffer, Stride));
        Assert.True(renderer.ParallaxPoseOfSlot(0).YawDegrees > 0);
    }

    [StaFact]
    public void DualStack_AddsTheCursorIncrementToTheRandomPoseAndReturnsToIt()
    {
        var config = CreateParallaxConfig(randomPerspective: true);
        Point? cursor = new Point(-4000, -4000);
        using var renderer = CreateParallaxRenderer(() => cursor);
        renderer.Rebuild(config);
        var buffer = new byte[Stride * Height];
        SettleRestingFrame(renderer, buffer, HoldPhase);

        var basePose = renderer.ParallaxPoseOfSlot(0);
        Assert.True(Math.Abs(basePose.YawDegrees) > 1, "The random 3D base pose must not be flat.");
        var randomBaseImage = (byte[])buffer.Clone();

        var rect = renderer.VisibleRectOfSlot(0);
        cursor = new Point(rect.Left + rect.Width * 0.9, rect.Top + rect.Height * 0.5);
        ConvergeFrames(renderer, buffer, HoldPhase, 0.04);

        var yawCeiling = config.Animation.PerspectiveYawMax * 1.5;
        var pitchCeiling = config.Animation.PerspectivePitchMax * 1.5;
        var tiltedPose = renderer.ParallaxPoseOfSlot(0);
        Assert.Equal(
            Math.Clamp(basePose.YawDegrees + 0.8 * 0.3 * config.Animation.PerspectiveYawMax, -yawCeiling, yawCeiling),
            tiltedPose.YawDegrees,
            6);
        Assert.Equal(
            basePose.PitchDegrees,
            tiltedPose.PitchDegrees,
            6);
        Assert.Equal(basePose.RollDegrees, tiltedPose.RollDegrees, 9);
        Assert.Equal(basePose.PerspectiveStrength, tiltedPose.PerspectiveStrength, 9);
        Assert.NotEqual(randomBaseImage, buffer);

        // Leaving the stage returns to the line's random pose, not a flat plane.
        cursor = new Point(-4000, -4000);
        ConvergeFrames(renderer, buffer, HoldPhase, 0.04);
        var returned = renderer.ParallaxPoseOfSlot(0);
        Assert.Equal(basePose.YawDegrees, returned.YawDegrees, 6);
        Assert.Equal(basePose.PitchDegrees, returned.PitchDegrees, 6);
        Assert.Equal(basePose.RollDegrees, returned.RollDegrees, 6);
        Assert.Equal(randomBaseImage, buffer);
        Assert.False(renderer.RenderFrame(HoldPhase, 0.04, buffer, Stride));
    }

    [StaFact]
    public void TwoLines_ReactIndependentlyToTheSameCursor()
    {
        var config = CreateParallaxConfig(randomPerspective: false, visibleLines: 2);
        Point? cursor = new Point(-4000, -4000);
        using var renderer = CreateParallaxRenderer(() => cursor);
        renderer.Rebuild(config);
        var buffer = new byte[Stride * Height];
        SettleRestingFrame(renderer, buffer, HoldPhase);

        var first = renderer.VisibleRectOfSlot(0);
        var second = renderer.VisibleRectOfSlot(1);
        Assert.True(
            Separation(first, second) > 0,
            "The two slots must be distinct on the stage.");
        var resting = (byte[])buffer.Clone();

        cursor = new Point(first.Left + first.Width * 0.9, first.Top + first.Height * 0.9);
        ConvergeFrames(renderer, buffer, HoldPhase, 0.04);

        Assert.True(renderer.ParallaxPoseOfSlot(0).YawDegrees > 1);
        Assert.Equal(0, renderer.ParallaxPoseOfSlot(1).YawDegrees, 6);
        Assert.Equal(0, renderer.ParallaxPoseOfSlot(1).PitchDegrees, 6);
        Assert.NotEqual(resting, buffer);

        cursor = new Point(second.Left + second.Width * 0.1, second.Top + second.Height * 0.1);
        ConvergeFrames(renderer, buffer, HoldPhase, 0.04);

        Assert.Equal(0, renderer.ParallaxPoseOfSlot(0).YawDegrees, 6);
        Assert.Equal(0, renderer.ParallaxPoseOfSlot(0).PitchDegrees, 6);
        Assert.True(Math.Abs(renderer.ParallaxPoseOfSlot(1).YawDegrees) > 1);
    }

    [StaFact]
    public void CursorIsOnlyReadWhenParallaxIsOnAndLinesExist()
    {
        var reads = 0;

        // Switch off: the stage behaves as before and never consults the source.
        var offConfig = AppConfig.CreateDefault();
        offConfig.Layout.MaxVisibleLines = 1;
        offConfig.Animation.FloatAmplitude = 0;
        offConfig.Animation.ShakeAmplitude = 0;
        offConfig.Animation.PerspectiveParallax = false;
        using (var renderer = CreateParallaxRenderer(() =>
        {
            reads++;
            return new Point(640, 360);
        }))
        {
            renderer.Rebuild(offConfig);
            var buffer = new byte[Stride * Height];
            SettleRestingFrame(renderer, buffer, HoldPhase);
            Assert.Equal(0, reads);
        }

        // Switch on, but no lines built yet: there is nothing to sample for.
        using (var renderer = CreateParallaxRenderer(() =>
        {
            reads++;
            return new Point(640, 360);
        }))
        {
            var buffer = new byte[Stride * Height];
            Assert.False(renderer.RenderFrame(TimeSpan.Zero, 0, buffer, Stride));
            Assert.Equal(0, reads);
        }
    }

    [StaFact]
    public void CursorLeavingTheStageLayer_ClearsTheTiltSmoothlyBackToTheBasePose()
    {
        var config = CreateParallaxConfig(randomPerspective: false);
        Point? cursor = null;
        using var renderer = CreateParallaxRenderer(() => cursor);
        renderer.Rebuild(config);
        var buffer = new byte[Stride * Height];
        SettleRestingFrame(renderer, buffer, HoldPhase);
        var flat = (byte[])buffer.Clone();

        var rect = renderer.VisibleRectOfSlot(0);
        cursor = new Point(rect.Left + rect.Width * 0.9, rect.Top + rect.Height * 0.5);
        ConvergeFrames(renderer, buffer, HoldPhase, 0.04);
        Assert.True(renderer.ParallaxPoseOfSlot(0).YawDegrees > 1);
        Assert.NotEqual(flat, buffer);

        // The view returns null once the cursor leaves the visible stage
        // layer; the line must still glide back to flat instead of holding
        // the last tilted pose.
        cursor = null;
        var returnSteps = ConvergeFrames(renderer, buffer, HoldPhase, 0.04);
        Assert.InRange(returnSteps, 1, 199);
        Assert.Equal(0, renderer.ParallaxPoseOfSlot(0).YawDegrees, 6);
        Assert.Equal(0, renderer.ParallaxPoseOfSlot(0).PitchDegrees, 6);
        Assert.Equal(flat, buffer);
        Assert.False(renderer.RenderFrame(HoldPhase, 0.04, buffer, Stride));
    }

    [StaFact]
    public void ExitingLine_DropsTheMouseTiltAndIgnoresTheCursorUntilTheExitEnds()
    {
        var config = CreateParallaxConfig(randomPerspective: false);
        Point? cursor = null;
        using var tilted = CreateParallaxRenderer(() => cursor);
        using var reference = CreateParallaxRenderer(() => new Point(-4000, -4000));
        tilted.Rebuild(config);
        reference.Rebuild(config);
        var tiltedBuffer = new byte[Stride * Height];
        var referenceBuffer = new byte[Stride * Height];
        SettleRestingFrame(tilted, tiltedBuffer, HoldPhase);
        SettleRestingFrame(reference, referenceBuffer, HoldPhase);
        var flat = (byte[])tiltedBuffer.Clone();
        Assert.Equal(flat, referenceBuffer);

        var rect = tilted.VisibleRectOfSlot(0);
        cursor = new Point(rect.Left + rect.Width * 0.9, rect.Top + rect.Height * 0.5);
        ConvergeFrames(tilted, tiltedBuffer, HoldPhase, 0.04);
        Assert.True(tilted.ParallaxPoseOfSlot(0).YawDegrees > 1);
        Assert.NotEqual(flat, tiltedBuffer);

        // Jump past the hold phase so the line begins its exit while the
        // cursor is still inside the lyric's recognition circle: the exit starts from the
        // base pose and renders with the plain layout matrix, exactly like
        // the no-cursor reference (desktop fading copies use applyParallax:false).
        var exitStart = TimeSpan.FromSeconds(7.5);
        Assert.True(tilted.RenderFrame(exitStart, 0.04, tiltedBuffer, Stride));
        Assert.True(reference.RenderFrame(exitStart, 0.04, referenceBuffer, Stride));
        Assert.Equal(0, tilted.ParallaxPoseOfSlot(0).YawDegrees, 6);
        Assert.Equal(0, tilted.ParallaxPoseOfSlot(0).PitchDegrees, 6);
        Assert.Equal(referenceBuffer, tiltedBuffer);

        for (var step = 1; step <= 4; step++)
        {
            var now = exitStart + TimeSpan.FromMilliseconds(40 * step);
            var tiltedRendered = tilted.RenderFrame(now, 0.04, tiltedBuffer, Stride);
            var referenceRendered = reference.RenderFrame(now, 0.04, referenceBuffer, Stride);
            Assert.Equal(referenceRendered, tiltedRendered);
            Assert.Equal(0, tilted.ParallaxPoseOfSlot(0).YawDegrees, 6);
            Assert.Equal(0, tilted.ParallaxPoseOfSlot(0).PitchDegrees, 6);
            if (tiltedRendered)
            {
                Assert.Equal(referenceBuffer, tiltedBuffer);
            }
        }
    }

    [StaTheory]
    [InlineData(GlyphMaterial.Acrylic)]
    [InlineData(GlyphMaterial.Frosted)]
    public void BakedMaterial_RendersThroughTheSharedPathAndRebuildsOnConfigChange(GlyphMaterial material)
    {
        // A flat, motionless line that has finished popping rests in its hold
        // phase at 5.5 s, so the frame depends only on the baked glyph style.
        var config = AppConfig.CreateDefault();
        config.Layout.MaxVisibleLines = 1;
        config.Animation.FloatAmplitude = 0;
        config.Animation.ShakeAmplitude = 0;

        using var renderer = CreateRenderer();
        renderer.Rebuild(config);
        var standard = new byte[Stride * Height];
        renderer.RenderFrame(TimeSpan.Zero, 0, standard, Stride);
        Assert.True(renderer.RenderFrame(TimeSpan.FromSeconds(5.5), 0, standard, Stride));
        Assert.Contains(EnumerateAlphas(standard), alpha => alpha > 0);
        var popped = renderer.FirstLinePoppedUnits;

        config.Appearance.Material = material;
        config.Appearance.MaterialStrength = 0.8;
        renderer.Rebuild(config, preservePlayback: true);

        // The style rebuild keeps the played position instead of restarting.
        Assert.Equal(popped, renderer.FirstLinePoppedUnits);

        var baked = new byte[Stride * Height];
        renderer.RenderFrame(TimeSpan.Zero, 0, baked, Stride);
        Assert.True(renderer.RenderFrame(TimeSpan.FromSeconds(5.5), 0, baked, Stride));

        Assert.Contains(EnumerateAlphas(baked), alpha => alpha > 0);
        Assert.NotEqual(standard, baked);

        for (var index = 0; index < baked.Length; index += 4)
        {
            var alpha = baked[index + 3];
            Assert.True(
                baked[index] <= alpha && baked[index + 1] <= alpha && baked[index + 2] <= alpha,
                $"Stage pixel {index / 4} is not premultiplied with the {material} material.");
        }
    }

    [StaFact]
    public void CoverTint_RendersWithTheInjectedPaletteColours()
    {
        var source = new CoverPaletteSource { Current = PaletteA };
        var config = CreateCoverTintConfig(manualColor: "#123456");
        using var renderer = CreateCoverTintRenderer(source);

        var frame = RenderRestingFrame(renderer, config, preservePlayback: false);

        Assert.True(
            ContainsColor(frame, PaletteA.Primary),
            "Expected the stage frame to be filled with the injected cover primary.");
        Assert.False(
            ContainsColor(frame, new CoverColor(0x12, 0x34, 0x56)),
            "The manual single colour must not be used while cover tinting is on.");
    }

    [StaFact]
    public void CoverTint_DifferentPalettesRenderDifferentFrames_AndRebuildFollowsTheSource()
    {
        var source = new CoverPaletteSource { Current = PaletteA };
        var config = CreateCoverTintConfig(manualColor: "#123456");
        using var renderer = CreateCoverTintRenderer(source);

        var frameA = RenderRestingFrame(renderer, config, preservePlayback: false);
        Assert.True(ContainsColor(frameA, PaletteA.Primary));
        Assert.False(ContainsColor(frameA, PaletteB.Primary));
        var popped = renderer.FirstLinePoppedUnits;

        // A track change points the source at another palette; the rebuild
        // keeps the played position, exactly like StageView.Refresh does.
        source.Current = PaletteB;
        var frameB = RenderRestingFrame(renderer, config, preservePlayback: true);

        Assert.Equal(popped, renderer.FirstLinePoppedUnits);
        Assert.True(ContainsColor(frameB, PaletteB.Primary));
        Assert.False(ContainsColor(frameB, PaletteA.Primary));
        Assert.NotEqual(frameA, frameB);
    }

    [StaFact]
    public void CoverTintOff_IgnoresTheInjectedPalette()
    {
        var config = CreateCoverTintConfig(manualColor: "#33AA55", coverTint: false);
        using var withSource = CreateCoverTintRenderer(new CoverPaletteSource { Current = PaletteA });
        using var withoutSource = CreateCoverTintRenderer(null);

        var withSourceFrame = RenderRestingFrame(withSource, config, preservePlayback: false);
        var withoutSourceFrame = RenderRestingFrame(withoutSource, config, preservePlayback: false);

        Assert.Equal(withoutSourceFrame, withSourceFrame);
        Assert.True(ContainsColor(withSourceFrame, new CoverColor(0x33, 0xAA, 0x55)));
        Assert.False(ContainsColor(withSourceFrame, PaletteA.Primary));
    }

    [StaFact]
    public void CoverTintWithoutPalette_FallsBackToTheDemoCoverPalette()
    {
        var config = CreateCoverTintConfig(manualColor: "#123456");
        using var noSource = CreateCoverTintRenderer(null);
        using var emptySource = CreateCoverTintRenderer(new CoverPaletteSource());
        using var demoSource = CreateCoverTintRenderer(new CoverPaletteSource { Current = DemoCoverPalette.Default });

        var noSourceFrame = RenderRestingFrame(noSource, config, preservePlayback: false);
        var emptySourceFrame = RenderRestingFrame(emptySource, config, preservePlayback: false);
        var demoFrame = RenderRestingFrame(demoSource, config, preservePlayback: false);

        Assert.True(ContainsColor(noSourceFrame, DemoCoverPalette.Default.Primary));
        Assert.False(ContainsColor(noSourceFrame, new CoverColor(0x12, 0x34, 0x56)));
        Assert.Equal(demoFrame, noSourceFrame);
        Assert.Equal(demoFrame, emptySourceFrame);
    }

    [StaFact]
    public void LargerFont_ChangesTheVisiblePixelCount()
    {
        using var renderer = CreateRenderer();

        var small = AppConfig.CreateDefault();
        small.Appearance.FontSize = 24;
        renderer.Rebuild(small);
        var smallBuffer = new byte[Stride * Height];
        renderer.RenderFrame(TimeSpan.Zero, 0, smallBuffer, Stride);
        Assert.True(renderer.RenderFrame(TimeSpan.FromMilliseconds(60), 0, smallBuffer, Stride));
        var smallCount = CountVisible(smallBuffer);

        var large = AppConfig.CreateDefault();
        large.Appearance.FontSize = 72;
        renderer.Rebuild(large);
        var largeBuffer = new byte[Stride * Height];
        renderer.RenderFrame(TimeSpan.Zero, 0, largeBuffer, Stride);
        Assert.True(renderer.RenderFrame(TimeSpan.FromMilliseconds(60), 0, largeBuffer, Stride));
        var largeCount = CountVisible(largeBuffer);

        Assert.True(smallCount > 0, "The small-font frame must contain visible pixels.");
        Assert.NotEqual(smallCount, largeCount);
    }

    [StaFact]
    public void Dispose_ThenRender_ThrowsAndSecondDisposeIsSafe()
    {
        var renderer = CreateRenderer();
        renderer.Rebuild(AppConfig.CreateDefault());
        Assert.True(renderer.StageBufferBytes > 0, "The stage buffer must exist before Dispose.");

        renderer.Dispose();

        // The ~3.6 MB virtual screen is released immediately, not left to the GC.
        Assert.Equal(0, renderer.StageBufferBytes);

        var buffer = new byte[Stride * Height];
        Assert.Throws<ObjectDisposedException>(() =>
            renderer.RenderFrame(TimeSpan.Zero, 0, buffer, Stride));

        renderer.Dispose();
    }

    [StaFact]
    public void UsesItsOwnFourMegabyteGlyphCacheAndNoOverlayManager()
    {
        using var renderer = CreateRenderer();

        Assert.Equal(4L * 1024 * 1024, renderer.GlyphCacheBudgetBytes);
        AssertDoesNotReferenceOverlayManager(typeof(StageRenderer));
    }

    [StaFact]
    public void ScaleBilinear_PreservesTopDownRowOrder()
    {
        // 2x2 premultiplied BGRA: top row red, bottom row blue.
        var source = new byte[2 * 2 * 4];
        WritePixel(source, 2, 0, 0, blue: 0, green: 0, red: 255);
        WritePixel(source, 2, 1, 0, blue: 0, green: 0, red: 255);
        WritePixel(source, 2, 0, 1, blue: 255, green: 0, red: 0);
        WritePixel(source, 2, 1, 1, blue: 255, green: 0, red: 0);

        var target = new byte[2 * 2 * 4];

        StageRenderer.ScaleBilinear(source, 2, 2, target, 2, 2, 2 * 4);

        Assert.Equal(255, target[(0 * 2 + 0) * 4 + 2]);
        Assert.Equal(255, target[(1 * 2 + 0) * 4 + 0]);
        Assert.Equal(0, target[(1 * 2 + 0) * 4 + 2]);
    }

    // ---- Synthetic stage backdrop + glass preview (ticket #44) ----

    [StaFact]
    public void MaterialPreview_ShowsTheSyntheticBackdropOnlyWhileAMaterialIsActive()
    {
        using var renderer = CreateFullRenderer();
        var standard = RenderHoldFrame(renderer, CreateGlassConfig(GlyphMaterial.Standard, 0.5));

        // Standard keeps the transparent stage backdrop.
        Assert.True(CountTransparent(standard) > 100_000, "The Standard stage must keep its transparent backdrop.");

        // Zero strength equals Standard byte for byte: no backdrop, no glass.
        var zero = RenderHoldFrame(renderer, CreateGlassConfig(GlyphMaterial.Acrylic, 0));
        Assert.Equal(standard, zero);

        foreach (var material in new[] { GlyphMaterial.Acrylic, GlyphMaterial.Frosted })
        {
            var glass = RenderHoldFrame(renderer, CreateGlassConfig(material, 0.5));

            // The whole stage shows an opaque synthetic backdrop.
            Assert.Equal(0, CountTransparent(glass));
            Assert.All(EnumerateAlphas(glass), alpha => Assert.Equal(255, alpha));

            // ... and it is colourful, not a flat fill.
            var distinct = new HashSet<int>();
            for (var y = 0; y < FullHeight; y += 16)
            {
                for (var x = 0; x < StageRenderer.VirtualWidth; x += 16)
                {
                    var index = (y * StageRenderer.VirtualWidth + x) * 4;
                    distinct.Add((glass[index] >> 3) | ((glass[index + 1] >> 3) << 5) | ((glass[index + 2] >> 3) << 10));
                }
            }

            Assert.True(distinct.Count > 30, $"Expected a colourful backdrop, found only {distinct.Count} coarse colours.");
        }
    }

    [StaFact]
    public void MaterialPreview_BackgroundAnimatesWithRenderTime()
    {
        // Opacity 0 closes the fill so the frame is the bare synthetic backdrop.
        var config = CreateGlassConfig(GlyphMaterial.Acrylic, 0.5, fontSize: 48);
        config.Appearance.Opacity = 0;
        using var renderer = CreateFullRenderer();
        renderer.Rebuild(config);
        var region = SlotRegion(renderer, pad: 24);
        var frame0 = new byte[FullStride * FullHeight];
        var frame2 = new byte[FullStride * FullHeight];

        Assert.True(renderer.RenderFrame(TimeSpan.Zero, 0, frame0, FullStride));
        Assert.True(renderer.RenderFrame(TimeSpan.FromSeconds(2), 0, frame2, FullStride));

        // The slow animation moved the backdrop between the two instants.
        Assert.True(
            CountDifferentPixels(frame0, frame2, region) > 2000,
            "Expected the synthetic backdrop to move with render time.");

        // Re-rendering the same instant reproduces the same backdrop exactly.
        var again = new byte[FullStride * FullHeight];
        Assert.True(renderer.RenderFrame(TimeSpan.FromSeconds(2), 0, again, FullStride));
        Assert.True(FramesEqualInRegion(frame2, again, region), "The backdrop must be a pure function of render time.");
    }

    [StaFact]
    public void MaterialPreview_DiffersAcrossMaterialStrengthAndCoverTint()
    {
        using var renderer = CreateFullRenderer();
        var acrylic50 = RenderHoldFrame(renderer, CreateGlassConfig(GlyphMaterial.Acrylic, 0.5));
        var region = SlotRegion(renderer);
        var acrylic100 = RenderHoldFrame(renderer, CreateGlassConfig(GlyphMaterial.Acrylic, 1.0));
        var frosted50 = RenderHoldFrame(renderer, CreateGlassConfig(GlyphMaterial.Frosted, 0.5));
        var frosted100 = RenderHoldFrame(renderer, CreateGlassConfig(GlyphMaterial.Frosted, 1.0));

        AssertRegionDiffers(acrylic50, acrylic100, region, "acrylic 50% vs 100%");
        AssertRegionDiffers(frosted50, frosted100, region, "frosted 50% vs 100%");
        AssertRegionDiffers(acrylic50, frosted50, region, "acrylic vs frosted at 50%");
        AssertRegionDiffers(acrylic100, frosted100, region, "acrylic vs frosted at 100%");

        // Cover tint: the glass fill and shell take the cover palette colours.
        var source = new CoverPaletteSource { Current = PaletteA };
        using var tintRenderer = CreateFullRenderer(source);
        var tintConfig = CreateGlassConfig(GlyphMaterial.Acrylic, 0.6, singleColor: "#123456");
        tintConfig.Appearance.CoverTint = true;
        var frameA = RenderHoldFrame(tintRenderer, tintConfig);
        var tintRegion = SlotRegion(tintRenderer);
        var popped = tintRenderer.FirstLinePoppedUnits;

        var manualConfig = CreateGlassConfig(GlyphMaterial.Acrylic, 0.6, singleColor: "#123456");
        var manual = RenderHoldFrame(renderer, manualConfig);
        AssertRegionDiffers(frameA, manual, tintRegion, "cover palette vs manual colour");

        source.Current = PaletteB;
        var frameB = RenderHoldFrame(tintRenderer, tintConfig, preservePlayback: true);
        Assert.Equal(popped, tintRenderer.FirstLinePoppedUnits);
        AssertRegionDiffers(frameA, frameB, tintRegion, "cover palette A vs palette B");
        AssertPremultiplied(frameB);

        // Random colour paints each unit with its own palette tint, so the
        // glass frame changes with the colour mode as well.
        var randomConfig = CreateGlassConfig(GlyphMaterial.Acrylic, 0.6, singleColor: "#123456");
        randomConfig.Appearance.ColorMode = ColorMode.RandomColor;
        randomConfig.Appearance.Palette = PalettePreset.Neon;
        var random = RenderHoldFrame(renderer, randomConfig);
        AssertRegionDiffers(manual, random, tintRegion, "single colour vs random colour");
    }

    [Fact]
    public void GlassBlurModel_IsTheDwmBackdropBaselinePlusTheRecipeSupplement()
    {
        // Parity with the real desktop glass: the host backdrop already carries
        // a DWM blur of σ ≈ 30 px, and the recipe's Win2D Gaussian supplement
        // (BlurAmount DIPs) only adds on top in quadrature. The stage models
        // exactly that, so acrylic (3 DIP at 100%) and frosted (18 DIP) stay
        // close together instead of the old exaggerated 2 + 3·DIP ratio.
        var acrylicFull = StageRenderer.GlassBlurSigma(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 1.0));
        var frostedFull = StageRenderer.GlassBlurSigma(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Frosted, 1.0));
        var acrylicHalf = StageRenderer.GlassBlurSigma(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 0.5));
        var frostedHalf = StageRenderer.GlassBlurSigma(GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Frosted, 0.5));

        Assert.Equal(Math.Sqrt(30 * 30 + 3 * 3), acrylicFull, 6);
        Assert.Equal(Math.Sqrt(30 * 30 + 18 * 18), frostedFull, 6);
        Assert.Equal(Math.Sqrt(30 * 30 + 1.5 * 1.5), acrylicHalf, 6);
        Assert.Equal(Math.Sqrt(30 * 30 + 9 * 9), frostedHalf, 6);

        // The desktop ratio of the two blur supplements is ≈ 1.16 at 100% and
        // ≈ 1.04 at 50%, not the old 2.5×; strength still grows monotonically.
        Assert.InRange(frostedFull / acrylicFull, 1.10, 1.20);
        Assert.InRange(frostedHalf / acrylicHalf, 1.02, 1.06);
        Assert.True(acrylicFull > acrylicHalf);
        Assert.True(frostedFull > frostedHalf);
        Assert.True(frostedFull > acrylicFull);
        // Even at 0% material strength the stage uses the desktop baseline.
        Assert.Equal(30.0, StageRenderer.GlassBlurSigma(GlyphMaterialRecipe.None), 6);
    }

    [StaFact]
    public void MaterialPreview_BackdropDetail_IsFlattenedByTheDesktopBlurBaseline()
    {
        // Opacity 0 gives the bare, sharp synthetic wallpaper at the same
        // layout and instant as the glass frame, so the glass pixels are
        // exactly the pixels that differ from it.
        var backdropConfig = CreateGlassConfig(GlyphMaterial.Acrylic, 0.5, fontSize: 96);
        backdropConfig.Appearance.Opacity = 0;

        using var backdropRenderer = CreateFullRenderer();
        var backdrop = RenderHoldFrame(backdropRenderer, backdropConfig);
        var backdropRegion = SlotRegion(backdropRenderer, pad: 4);

        var contrasts = new Dictionary<string, double>();
        foreach (var material in new[] { GlyphMaterial.Acrylic, GlyphMaterial.Frosted })
        {
            foreach (var strength in new[] { 0.5, 1.0 })
            {
                using var renderer = CreateFullRenderer();
                var frame = RenderHoldFrame(renderer, CreateGlassConfig(material, strength, fontSize: 96));
                var region = SlotRegion(renderer, pad: 4);
                Assert.Equal(backdropRegion, region);

                var (glassContrast, backdropContrast, interior, peaks, calm) = MeasureBackdropDetail(frame, backdrop, region);
                _output.WriteLine(
                    $"{material} @ {strength:P0}: glass detail contrast {glassContrast:F2}, backdrop detail contrast {backdropContrast:F2}, fill interior {interior} px (detail peaks {peaks}, calm {calm})");

                // The wallpaper must carry real local detail behind the glass
                // (the light sparkles and the bokeh-orb edges), and enough of
                // that detail must land inside the glyph fill for the
                // comparison to mean something.
                Assert.True(interior > 500, $"{material} @ {strength:P0}: expected enough glass fill interior pixels, found {interior}.");
                Assert.True(peaks >= 12, $"{material} @ {strength:P0}: expected wallpaper detail inside the fill, found only {peaks} peak pixels.");
                Assert.True(calm >= 200, $"{material} @ {strength:P0}: expected calm wallpaper pixels inside the fill, found only {calm}.");
                Assert.True(backdropContrast > 20, $"Expected a wallpaper with visible local detail, got {backdropContrast:F2} luma.");

                // The sparkles and bokeh edges are far finer than the desktop
                // blur baseline (σ ≈ 30 px): the glass fill flattens them almost
                // completely, exactly like the DWM host backdrop behind the
                // real glyph. The glass fill still changes the pixels (tint,
                // lift, fill, shell), it just no longer shows the detail.
                Assert.True(
                    Math.Abs(glassContrast) < backdropContrast * 0.25,
                    $"{material} @ {strength:P0}: the wallpaper detail is not flattened by the desktop blur baseline ({glassContrast:F2} vs {backdropContrast:F2}).");
                contrasts[$"{material}-{strength}"] = Math.Abs(glassContrast);
            }
        }

        // The shared σ30 baseline flattens the sparkles and bokeh edges in
        // every case: what is left is residual tint/sheen/grain weighting, a
        // few luma levels at most out of the wallpaper's tens, so no
        // exaggerated acrylic > frosted × 2 detail ratio remains at this
        // scale. The blur ordering itself is locked by
        // GlassBlurModel_IsTheDwmBackdropBaselinePlusTheRecipeSupplement.
        Assert.All(contrasts.Values, value => Assert.InRange(value, 0, 8.0));
    }

    [StaFact]
    public void GlassPreview_NeverTakesThePartialCompositePath_SoNewLinesCannotStackBackdropPatches()
    {
        // The glass preview's synthetic backdrop is animated, so a degraded
        // single-slot frame would repaint one rectangle with a newer backdrop
        // over older pixels elsewhere. Every glass-preview frame must be a
        // full-stage composite instead.
        var glass = CreateGlassConfig(GlyphMaterial.Acrylic, 0.5, fontSize: 72);
        glass.Layout.MaxVisibleLines = 2;
        using var renderer = CreateFullRenderer();
        renderer.Rebuild(glass);
        var buffer = new byte[FullStride * FullHeight];
        Assert.True(renderer.RenderFrame(TimeSpan.Zero, 0, buffer, FullStride));

        renderer.ForceDegradeNextFrameForTests();
        Assert.True(renderer.RenderFrame(TimeSpan.FromMilliseconds(60), 0.016, buffer, FullStride));

        Assert.False(renderer.LastFrameUsedPartialComposite);

        // Standard mode keeps the budget guard's single-slot optimization.
        var standard = AppConfig.CreateDefault();
        standard.Layout.MaxVisibleLines = 2;
        using var standardRenderer = CreateFullRenderer();
        standardRenderer.Rebuild(standard);
        var standardBuffer = new byte[FullStride * FullHeight];
        Assert.True(standardRenderer.RenderFrame(TimeSpan.Zero, 0, standardBuffer, FullStride));

        standardRenderer.ForceDegradeNextFrameForTests();
        Assert.True(standardRenderer.RenderFrame(TimeSpan.FromMilliseconds(60), 0.016, standardBuffer, FullStride));

        Assert.True(standardRenderer.LastFrameUsedPartialComposite);
    }

    [StaFact]
    public void MaterialPreview_LowStrength_StartsCloseToStandardAndRevealsTheBackdropGradually()
    {
        // A strong coloured fill makes the difference between the opaque
        // Standard glyph and the glass fill unmistakable.
        const string FillColour = "#E02020";
        var backdropConfig = CreateGlassConfig(GlyphMaterial.Acrylic, 0.5, singleColor: FillColour, fontSize: 72);
        backdropConfig.Appearance.Opacity = 0;
        using var backdropRenderer = CreateFullRenderer();
        var backdrop = RenderHoldFrame(backdropRenderer, backdropConfig);
        var region = SlotRegion(backdropRenderer, pad: 4);

        // Reference: the Standard opaque fill colour inside the glyph.
        using var standardRenderer = CreateFullRenderer();
        var standard = RenderHoldFrame(standardRenderer, CreateGlassConfig(GlyphMaterial.Standard, 0.5, singleColor: FillColour, fontSize: 72));
        double standardR = 0, standardG = 0, standardB = 0;
        var standardCount = 0;
        for (var y = region.Top + 2; y < region.Bottom - 2; y++)
        {
            for (var x = region.Left + 2; x < region.Right - 2; x++)
            {
                var index = (y * StageRenderer.VirtualWidth + x) * 4;
                if (standard[index + 3] == 255 && standard[index + 2] - standard[index] > 80)
                {
                    standardB += standard[index];
                    standardG += standard[index + 1];
                    standardR += standard[index + 2];
                    standardCount++;
                }
            }
        }

        Assert.True(standardCount > 500, $"Expected Standard fill pixels, found {standardCount}.");
        standardR /= standardCount;
        standardG /= standardCount;
        standardB /= standardCount;

        (double Distance, double Luma) MeasureGlass(double strength)
        {
            using var renderer = CreateFullRenderer();
            var frame = RenderHoldFrame(renderer, CreateGlassConfig(GlyphMaterial.Acrylic, strength, singleColor: FillColour, fontSize: 72));
            double r = 0, g = 0, b = 0;
            var count = 0;
            for (var y = region.Top + 1; y < region.Bottom - 1; y++)
            {
                for (var x = region.Left + 1; x < region.Right - 1; x++)
                {
                    var index = (y * StageRenderer.VirtualWidth + x) * 4;
                    if (frame[index] == backdrop[index] && frame[index + 1] == backdrop[index + 1] && frame[index + 2] == backdrop[index + 2])
                    {
                        continue;
                    }

                    // Only pixels whose whole 3x3 neighbourhood is glass.
                    var interior = true;
                    for (var dy = -1; dy <= 1 && interior; dy++)
                    {
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            var n = ((y + dy) * StageRenderer.VirtualWidth + x + dx) * 4;
                            if (frame[n] == backdrop[n] && frame[n + 1] == backdrop[n + 1] && frame[n + 2] == backdrop[n + 2])
                            {
                                interior = false;
                                break;
                            }
                        }
                    }

                    if (!interior)
                    {
                        continue;
                    }

                    b += frame[index];
                    g += frame[index + 1];
                    r += frame[index + 2];
                    count++;
                }
            }

            Assert.True(count > 500, $"Expected enough glass interior pixels at {strength:P0}, got {count}.");
            r /= count;
            g /= count;
            b /= count;
            var distance = Math.Abs(r - standardR) + Math.Abs(g - standardG) + Math.Abs(b - standardB);
            return (distance, 0.114 * b + 0.587 * g + 0.299 * r);
        }

        var nearZero = MeasureGlass(0.02);
        var quarter = MeasureGlass(0.25);
        var full = MeasureGlass(1.0);
        _output.WriteLine($"Standard fill ({standardR:F0},{standardG:F0},{standardB:F0}); distance to Standard: 2% {nearZero.Distance:F0}, 25% {quarter.Distance:F0}, 100% {full.Distance:F0}");

        // Just above 0% the glyph is still nearly the opaque Standard fill (the
        // shell carries the glyph colour with (1 - s)^4), so there is no abrupt
        // jump from Standard to a fully transparent glass fill.
        Assert.True(
            nearZero.Distance < 60,
            $"Expected 2% strength to stay close to the Standard fill, distance was {nearZero.Distance:F0}.");
        Assert.True(
            nearZero.Distance < full.Distance * 0.5,
            $"Expected 2% ({nearZero.Distance:F0}) to be far closer to Standard than 100% ({full.Distance:F0}).");

        // Higher strength progressively reveals the blurred backdrop: the fill
        // moves away from the opaque glyph colour toward the glass look.
        Assert.True(
            quarter.Distance > nearZero.Distance + 5,
            $"Expected 25% to reveal more backdrop than 2%: {nearZero.Distance:F0} -> {quarter.Distance:F0}.");
        Assert.True(
            full.Distance > quarter.Distance + 5,
            $"Expected 100% to reveal more backdrop than 25%: {quarter.Distance:F0} -> {full.Distance:F0}.");
    }

    [StaFact]
    public void MaterialPreview_FrostedIsMilkyAndMatteWhileAcrylicStaysVivid()
    {
        // The bare synthetic backdrop (opacity 0) at the same layout and
        // instant: pixels that differ from it in the glass frame are the glass.
        var backdropConfig = CreateGlassConfig(GlyphMaterial.Acrylic, 0.5, fontSize: 72);
        backdropConfig.Appearance.Opacity = 0;
        using var backdropRenderer = CreateFullRenderer();
        var backdrop = RenderHoldFrame(backdropRenderer, backdropConfig);
        var region = SlotRegion(backdropRenderer, pad: 4);

        (double Luma, double Chroma, int Count) MeasureGlass(GlyphMaterial material, double strength)
        {
            using var renderer = CreateFullRenderer();
            var frame = RenderHoldFrame(renderer, CreateGlassConfig(material, strength, fontSize: 72));
            double luma = 0, chroma = 0;
            var count = 0;
            for (var y = region.Top + 1; y < region.Bottom - 1; y++)
            {
                for (var x = region.Left + 1; x < region.Right - 1; x++)
                {
                    var index = (y * StageRenderer.VirtualWidth + x) * 4;
                    var changed = frame[index] != backdrop[index]
                                  || frame[index + 1] != backdrop[index + 1]
                                  || frame[index + 2] != backdrop[index + 2];
                    if (!changed)
                    {
                        continue;
                    }

                    // Only fill pixels whose whole 3x3 neighbourhood is glass:
                    // the anti-aliased rim blends with the sharp backdrop.
                    var interior = true;
                    for (var dy = -1; dy <= 1 && interior; dy++)
                    {
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            var n = ((y + dy) * StageRenderer.VirtualWidth + x + dx) * 4;
                            if (frame[n] == backdrop[n] && frame[n + 1] == backdrop[n + 1] && frame[n + 2] == backdrop[n + 2])
                            {
                                interior = false;
                                break;
                            }
                        }
                    }

                    if (!interior)
                    {
                        continue;
                    }

                    var blue = frame[index];
                    var green = frame[index + 1];
                    var red = frame[index + 2];
                    luma += 0.114 * blue + 0.587 * green + 0.299 * red;
                    chroma += Math.Max(red, Math.Max(green, blue)) - Math.Min(red, Math.Min(green, blue));
                    count++;
                }
            }

            Assert.True(count > 500, $"{material} @ {strength:P0}: expected enough glass interior pixels, got {count}.");
            return (luma / count, chroma / count, count);
        }

        var acrylic50 = MeasureGlass(GlyphMaterial.Acrylic, 0.5);
        var acrylic100 = MeasureGlass(GlyphMaterial.Acrylic, 1.0);
        var frosted50 = MeasureGlass(GlyphMaterial.Frosted, 0.5);
        var frosted100 = MeasureGlass(GlyphMaterial.Frosted, 1.0);
        _output.WriteLine($"Acrylic 50%: luma {acrylic50.Luma:F1} chroma {acrylic50.Chroma:F1}; Acrylic 100%: luma {acrylic100.Luma:F1} chroma {acrylic100.Chroma:F1}");
        _output.WriteLine($"Frosted 50%: luma {frosted50.Luma:F1} chroma {frosted50.Chroma:F1}; Frosted 100%: luma {frosted100.Luma:F1} chroma {frosted100.Chroma:F1}");

        // Frosted is the milky matte material: brighter (luminosity lift plus
        // matte contrast compression and the high-opacity haze) and much less
        // colourful (desaturation plus the opaque matte tint film).
        Assert.True(frosted50.Luma > acrylic50.Luma + 10, $"Expected frosted 50% to be milkier than acrylic: {frosted50.Luma:F1} vs {acrylic50.Luma:F1}.");
        Assert.True(frosted100.Luma > acrylic100.Luma + 10, $"Expected frosted 100% to be milkier than acrylic: {frosted100.Luma:F1} vs {acrylic100.Luma:F1}.");
        Assert.True(frosted50.Chroma < acrylic50.Chroma * 0.75, $"Expected frosted 50% to be less vivid than acrylic: {frosted50.Chroma:F1} vs {acrylic50.Chroma:F1}.");
        Assert.True(frosted100.Chroma < acrylic100.Chroma * 0.6, $"Expected frosted 100% to be less vivid than acrylic: {frosted100.Chroma:F1} vs {acrylic100.Chroma:F1}.");

        // Both materials grow with strength: the matte milkiness of frosted
        // rises and the acrylic fill gains lift too.
        Assert.True(frosted100.Luma > frosted50.Luma, $"Expected frosted to get milkier with strength: {frosted50.Luma:F1} -> {frosted100.Luma:F1}.");
        Assert.True(frosted100.Chroma < frosted50.Chroma, $"Expected frosted to lose chroma with strength: {frosted50.Chroma:F1} -> {frosted100.Chroma:F1}.");
        Assert.True(acrylic100.Luma > acrylic50.Luma, $"Expected acrylic lift to grow with strength: {acrylic50.Luma:F1} -> {acrylic100.Luma:F1}.");
    }

    [StaFact]
    public void MaterialPreview_KeepsPlaybackAndRebuildsOnMaterialAndStrengthChange()
    {
        var config = CreateGlassConfig(GlyphMaterial.Standard, 0.5);
        using var renderer = CreateFullRenderer();
        var standard = RenderHoldFrame(renderer, config);
        var region = SlotRegion(renderer);
        var popped = renderer.FirstLinePoppedUnits;
        Assert.True(popped > 2, "The test needs a line that has finished popping.");

        config.Appearance.Material = GlyphMaterial.Acrylic;
        config.Appearance.MaterialStrength = 0.5;
        var acrylic50 = RenderHoldFrame(renderer, config, preservePlayback: true);
        Assert.Equal(popped, renderer.FirstLinePoppedUnits);
        AssertRegionDiffers(standard, acrylic50, region, "standard vs acrylic 50%");
        AssertPremultiplied(acrylic50);

        config.Appearance.MaterialStrength = 1.0;
        var acrylic100 = RenderHoldFrame(renderer, config, preservePlayback: true);
        Assert.Equal(popped, renderer.FirstLinePoppedUnits);
        AssertRegionDiffers(acrylic50, acrylic100, region, "acrylic 50% vs 100%");
        AssertPremultiplied(acrylic100);

        config.Appearance.Material = GlyphMaterial.Frosted;
        var frosted100 = RenderHoldFrame(renderer, config, preservePlayback: true);
        Assert.Equal(popped, renderer.FirstLinePoppedUnits);
        AssertRegionDiffers(acrylic100, frosted100, region, "acrylic vs frosted at 100%");
        AssertPremultiplied(frosted100);
    }

    private static StageRenderer CreateFullRenderer(ICoverPaletteSource? source = null) =>
        new(StageRenderer.VirtualWidth, StageRenderer.VirtualHeight, _ => { }, coverPaletteSource: source);

    /// <summary>
    /// A flat-ish, motionless glass-preview configuration: one line, no float,
    /// shake or jitter, no outline or glow (so the only ink outside the fill
    /// mask is the shell tint) and the requested material. The 3D layout stays
    /// on so the slot's visible rect is well defined on the stage.
    /// </summary>
    private static AppConfig CreateGlassConfig(
        GlyphMaterial material,
        double strength,
        string singleColor = "#FFFFFF",
        double fontSize = 64)
    {
        var config = AppConfig.CreateDefault();
        config.Layout.MaxVisibleLines = 1;
        config.Animation.FloatAmplitude = 0;
        config.Animation.ShakeAmplitude = 0;
        config.Animation.JitterPixels = 0;
        config.Animation.JitterDegrees = 0;
        config.Appearance.FontSize = fontSize;
        config.Appearance.OutlineEnabled = false;
        config.Appearance.GlowStrength = 0;
        config.Appearance.ColorMode = ColorMode.SingleColor;
        config.Appearance.SingleColor = singleColor;
        config.Appearance.Material = material;
        config.Appearance.MaterialStrength = strength;
        return config;
    }

    /// <summary>Rebuilds, then renders the resting hold-phase frame at 5.5 s.</summary>
    private static byte[] RenderHoldFrame(StageRenderer renderer, AppConfig config, bool preservePlayback = false)
    {
        renderer.Rebuild(config, preservePlayback);
        var buffer = new byte[FullStride * FullHeight];
        renderer.RenderFrame(TimeSpan.Zero, 0, buffer, FullStride);
        Assert.True(renderer.RenderFrame(TimeSpan.FromSeconds(5.5), 0, buffer, FullStride));
        return buffer;
    }

    /// <summary>
    /// The line's visible rect on the stage, padded and clipped. A degraded
    /// frame keeps the rest of the stage from the previous frame but always
    /// refreshes the redrawn line's own rectangle, so frame comparisons are
    /// made inside this region.
    /// </summary>
    private static (int Left, int Top, int Right, int Bottom) SlotRegion(StageRenderer renderer, int pad = 12)
    {
        var rect = renderer.VisibleRectOfSlot(0);
        Assert.True(rect.Width > 0 && rect.Height > 0, "The glass test configuration must keep the 3D layout for a visible rect.");
        return (
            Math.Clamp((int)Math.Floor(rect.Left) - pad, 0, StageRenderer.VirtualWidth),
            Math.Clamp((int)Math.Floor(rect.Top) - pad, 0, StageRenderer.VirtualHeight),
            Math.Clamp((int)Math.Ceiling(rect.Right) + pad, 0, StageRenderer.VirtualWidth),
            Math.Clamp((int)Math.Ceiling(rect.Bottom) + pad, 0, StageRenderer.VirtualHeight));
    }

    private static int CountTransparent(byte[] buffer)
    {
        var count = 0;
        for (var index = 3; index < buffer.Length; index += 4)
        {
            if (buffer[index] == 0)
            {
                count++;
            }
        }

        return count;
    }

    private static void AssertPremultiplied(byte[] buffer)
    {
        for (var index = 0; index < buffer.Length; index += 4)
        {
            var alpha = buffer[index + 3];
            Assert.True(
                buffer[index] <= alpha && buffer[index + 1] <= alpha && buffer[index + 2] <= alpha,
                $"Stage pixel {index / 4} is not premultiplied: B={buffer[index]} G={buffer[index + 1]} R={buffer[index + 2]} A={alpha}.");
        }
    }

    private static int CountDifferentPixels(byte[] first, byte[] second, (int Left, int Top, int Right, int Bottom) region)
    {
        var changed = 0;
        for (var y = region.Top; y < region.Bottom; y++)
        {
            for (var x = region.Left; x < region.Right; x++)
            {
                var index = (y * StageRenderer.VirtualWidth + x) * 4;
                if (first[index] != second[index]
                    || first[index + 1] != second[index + 1]
                    || first[index + 2] != second[index + 2]
                    || first[index + 3] != second[index + 3])
                {
                    changed++;
                }
            }
        }

        return changed;
    }

    private static bool FramesEqualInRegion(byte[] first, byte[] second, (int Left, int Top, int Right, int Bottom) region) =>
        CountDifferentPixels(first, second, region) == 0;

    private static void AssertRegionDiffers(byte[] first, byte[] second, (int Left, int Top, int Right, int Bottom) region, string what)
    {
        var changed = CountDifferentPixels(first, second, region);
        Assert.True(changed > 200, $"Expected the stage frame to change for {what}, only {changed} pixels differ.");
    }

    private static double Luma(byte[] buffer, int index) =>
        0.114 * buffer[index] + 0.587 * buffer[index + 1] + 0.299 * buffer[index + 2];

    /// <summary>
    /// Measures how much of the wallpaper's local detail survives inside the
    /// glass fill. Every fill interior pixel (a glass pixel whose whole 3×3
    /// neighbourhood is glass, i.e. the pixels that differ from the bare
    /// backdrop) is classified by the bare backdrop's own local high-pass at
    /// the same spot: its luma minus the mean of the four neighbours two
    /// pixels away along the axes. Positive peaks (the light sparkles and the
    /// steeper bokeh-orb edges) and calm pixels (the smooth gradient in
    /// between) form two groups; the contrast is the mean luma of the peaks
    /// minus the mean luma of the calm pixels, measured once on the bare
    /// backdrop and once on the glass frame. The backdrop is sharp everywhere,
    /// so both groups are classified identically and no pixel outside the
    /// glyph fill is ever read from the glass frame.
    /// </summary>
    private static (double GlassContrast, double BackdropContrast, int Interior, int Peaks, int Calm) MeasureBackdropDetail(
        byte[] frame,
        byte[] backdrop,
        (int Left, int Top, int Right, int Bottom) region)
    {
        const int Reach = 2;
        const double PeakThreshold = 2.5;
        const double CalmThreshold = 0.6;
        const int ReachBytes = Reach * 4;
        const int ReachRowBytes = Reach * StageRenderer.VirtualWidth * 4;

        bool Changed(int x, int y)
        {
            var index = (y * StageRenderer.VirtualWidth + x) * 4;
            return frame[index] != backdrop[index]
                || frame[index + 1] != backdrop[index + 1]
                || frame[index + 2] != backdrop[index + 2];
        }

        double glassPeak = 0, glassCalm = 0, backdropPeak = 0, backdropCalm = 0;
        int interior = 0, peaks = 0, calm = 0;
        for (var y = region.Top + Reach; y < region.Bottom - Reach; y++)
        {
            for (var x = region.Left + Reach; x < region.Right - Reach; x++)
            {
                if (!Changed(x, y))
                {
                    continue;
                }

                // Only the fill interior counts: pixels whose whole 3x3
                // neighbourhood is covered by glass. The anti-aliased rim of a
                // stroke blends with the sharp stage wallpaper, which would
                // otherwise dominate the smaller the glyph is.
                if (!Changed(x - 1, y) || !Changed(x + 1, y) || !Changed(x, y - 1) || !Changed(x, y + 1))
                {
                    continue;
                }

                interior++;
                var index = (y * StageRenderer.VirtualWidth + x) * 4;
                var backgroundLuma = Luma(backdrop, index);
                var detail = backgroundLuma
                             - (0.25 * (Luma(backdrop, index - ReachBytes)
                                        + Luma(backdrop, index + ReachBytes)
                                        + Luma(backdrop, index - ReachRowBytes)
                                        + Luma(backdrop, index + ReachRowBytes)));
                var glassLuma = Luma(frame, index);
                if (detail >= PeakThreshold)
                {
                    peaks++;
                    backdropPeak += backgroundLuma;
                    glassPeak += glassLuma;
                }
                else if (Math.Abs(detail) <= CalmThreshold)
                {
                    calm++;
                    backdropCalm += backgroundLuma;
                    glassCalm += glassLuma;
                }
            }
        }

        if (peaks == 0 || calm == 0)
        {
            return (0, 0, interior, peaks, calm);
        }

        return (
            (glassPeak / peaks) - (glassCalm / calm),
            (backdropPeak / peaks) - (backdropCalm / calm),
            interior,
            peaks,
            calm);
    }

    /// <summary>
    /// One flat, motionless line whose glyph fill is the only colour change:
    /// 3D and glow are off so opaque glyph pixels keep the palette colour, and
    /// the manual single colour stays far from every fixture palette colour.
    /// </summary>
    private static AppConfig CreateCoverTintConfig(string manualColor, bool coverTint = true)
    {
        var config = AppConfig.CreateDefault();
        config.Layout.MaxVisibleLines = 1;
        config.Animation.FloatAmplitude = 0;
        config.Animation.ShakeAmplitude = 0;
        config.Animation.Perspective3D = false;
        config.Appearance.GlowStrength = 0;
        config.Appearance.ColorMode = ColorMode.SingleColor;
        config.Appearance.SingleColor = manualColor;
        config.Appearance.CoverTint = coverTint;
        return config;
    }

    /// <summary>Full-resolution stage (1:1 with the virtual screen) for colour checks.</summary>
    private static StageRenderer CreateCoverTintRenderer(ICoverPaletteSource? source) =>
        new(StageRenderer.VirtualWidth, StageRenderer.VirtualHeight, _ => { }, coverPaletteSource: source);

    /// <summary>Rebuilds, then renders the resting hold-phase frame at 5.5 s.</summary>
    private static byte[] RenderRestingFrame(StageRenderer renderer, AppConfig config, bool preservePlayback)
    {
        renderer.Rebuild(config, preservePlayback);
        var buffer = new byte[FullStride * FullHeight];
        renderer.RenderFrame(TimeSpan.Zero, 0, buffer, FullStride);
        Assert.True(renderer.RenderFrame(TimeSpan.FromSeconds(5.5), 0, buffer, FullStride));
        return buffer;
    }

    /// <summary>
    /// True when the premultiplied BGRA frame contains an opaque pixel within
    /// <paramref name="tolerance"/> of <paramref name="color"/> (glyph fill;
    /// the small tolerance absorbs bilinear edge sampling only).
    /// </summary>
    private static bool ContainsColor(byte[] buffer, CoverColor color, int tolerance = 16, int minAlpha = 240)
    {
        for (var index = 0; index + 3 < buffer.Length; index += 4)
        {
            if (buffer[index + 3] < minAlpha)
            {
                continue;
            }

            if (Math.Abs(buffer[index] - color.Blue) <= tolerance
                && Math.Abs(buffer[index + 1] - color.Green) <= tolerance
                && Math.Abs(buffer[index + 2] - color.Red) <= tolerance)
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<byte> EnumerateAlphas(byte[] buffer)
    {
        for (var index = 3; index < buffer.Length; index += 4)
        {
            yield return buffer[index];
        }
    }

    private static int CountVisible(byte[] buffer)
    {
        var count = 0;
        for (var index = 3; index < buffer.Length; index += 4)
        {
            if (buffer[index] > 0)
            {
                count++;
            }
        }

        return count;
    }

    private static void WritePixel(
        byte[] buffer,
        int width,
        int x,
        int y,
        byte blue,
        byte green,
        byte red)
    {
        var index = (y * width + x) * 4;
        buffer[index] = blue;
        buffer[index + 1] = green;
        buffer[index + 2] = red;
        buffer[index + 3] = 255;
    }

    private static void AssertDoesNotReferenceOverlayManager(Type type)
    {
        const BindingFlags flags =
            BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var overlayManager = typeof(OverlayManager);

        foreach (var field in type.GetFields(flags))
        {
            Assert.NotEqual(overlayManager, field.FieldType);
        }

        foreach (var property in type.GetProperties(flags))
        {
            Assert.NotEqual(overlayManager, property.PropertyType);
        }

        foreach (var constructor in type.GetConstructors(flags))
        {
            Assert.DoesNotContain(constructor.GetParameters(), parameter => parameter.ParameterType == overlayManager);
        }

        foreach (var method in type.GetMethods(flags))
        {
            Assert.NotEqual(overlayManager, method.ReturnType);
            Assert.DoesNotContain(method.GetParameters(), parameter => parameter.ParameterType == overlayManager);
        }
    }
}
