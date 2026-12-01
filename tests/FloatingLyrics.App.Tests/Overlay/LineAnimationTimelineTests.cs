using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Tests.Overlay;

/// <summary>
/// Locks down the pure timeline that replaces the WPF storyboards: pop timing,
/// the ambient float/shake step semantics, the six exits and the translation
/// fade. Scatter and reverse values are random, so only their seeded endpoints
/// and ranges are asserted.
/// </summary>
public class LineAnimationTimelineTests
{
    private static readonly TimeSpan Zero = TimeSpan.Zero;

    [StaFact]
    public void Pop_AtStart_IsTransparent()
    {
        var timeline = CreateTimeline(CreatePlan(1));

        timeline.Pop(0, true, Zero);
        var sample = timeline.Sample(Zero, 0);

        Assert.Equal(0, sample.Glyphs[0].Opacity, 9);
        Assert.False(sample.Glyphs[0].Visible);
    }

    [StaFact]
    public void Pop_Midway_UsesTheQuadraticFadeInCurve()
    {
        var timeline = CreateTimeline(CreatePlan(1));

        timeline.Pop(0, true, Zero);
        var sample = timeline.Sample(TimeSpan.FromMilliseconds(210), 0);

        Assert.Equal(0.75, sample.Glyphs[0].Opacity, 9);
        Assert.True(sample.Glyphs[0].Visible);
    }

    [StaFact]
    public void Pop_AtEnd_RestsAtTheFinalPose()
    {
        var plan = CreatePlan(1);
        var timeline = CreateTimeline(plan);

        timeline.Pop(0, true, Zero);
        var sample = timeline.Sample(TimeSpan.FromMilliseconds(420), 0);
        var glyph = sample.Glyphs[0];

        Assert.Equal(1, glyph.Opacity, 9);
        Assert.Equal(1, glyph.Scale, 9);
        Assert.Equal(plan.Glyphs[0].RestingRotation, glyph.Rotation, 9);
        Assert.Equal(0, glyph.OffsetX, 9);
        Assert.Equal(0, glyph.OffsetY, 9);
        Assert.True(glyph.Visible);
    }

    [StaFact]
    public void Pop_WithoutAnimation_StartsAtTheEndState()
    {
        var plan = CreatePlan(1);
        var timeline = CreateTimeline(plan);

        timeline.Pop(0, false, Zero);
        var glyph = timeline.Sample(Zero, 0).Glyphs[0];

        Assert.Equal(1, glyph.Opacity, 9);
        Assert.Equal(1, glyph.Scale, 9);
        Assert.Equal(plan.Glyphs[0].RestingRotation, glyph.Rotation, 9);
        Assert.Equal(0, glyph.OffsetX, 9);
        Assert.Equal(0, glyph.OffsetY, 9);
        Assert.True(glyph.Visible);
    }

    [StaFact]
    public void Pop_RepeatedAfterAnimatedPop_DoesNotRestart()
    {
        var timeline = CreateTimeline(CreatePlan(1));

        timeline.Pop(0, true, Zero);
        var before = timeline.Sample(TimeSpan.FromMilliseconds(300), 0);
        timeline.Pop(0, true, TimeSpan.FromMilliseconds(300));
        var after = timeline.Sample(TimeSpan.FromMilliseconds(300), 0);

        Assert.Equal(before.Glyphs[0].Opacity, after.Glyphs[0].Opacity, 12);
        Assert.Equal(before.Glyphs[0].Scale, after.Glyphs[0].Scale, 12);
        Assert.Equal(before.Glyphs[0].Rotation, after.Glyphs[0].Rotation, 12);
        Assert.True(after.Glyphs[0].Opacity > 0);
    }

    [StaFact]
    public void Pop_RepeatedAfterStaticPop_DoesNotStartAnAnimation()
    {
        var plan = CreatePlan(1);
        var timeline = CreateTimeline(plan);

        timeline.Pop(0, false, Zero);
        var before = timeline.Sample(Zero, 0).Glyphs[0];

        timeline.Pop(0, true, Zero);
        var after = timeline.Sample(Zero, 0).Glyphs[0];

        Assert.Equal(before.Opacity, after.Opacity, 12);
        Assert.Equal(before.Scale, after.Scale, 12);
        Assert.Equal(before.Rotation, after.Rotation, 12);
        Assert.Equal(before.OffsetX, after.OffsetX, 12);
        Assert.Equal(before.OffsetY, after.OffsetY, 12);

        // A later sample must still show the static end pose, not a fade-in.
        var later = timeline.Sample(TimeSpan.FromMilliseconds(100), 0).Glyphs[0];
        Assert.Equal(1, later.Opacity, 9);
        Assert.Equal(1, later.Scale, 9);
        Assert.Equal(plan.Glyphs[0].RestingRotation, later.Rotation, 9);
        Assert.Equal(0, later.OffsetX, 9);
        Assert.Equal(0, later.OffsetY, 9);
    }

    [StaFact]
    public void Motion_PauseHoldsTheOffset_AndResumeContinuesFromIt()
    {
        var animation = CreateAnimation(floatAmplitude: 10);
        var timeline = CreateTimeline(CreatePlan(2), animation, motionAllowed: true, seed: 42);

        var beforePause = timeline.Sample(Zero, 0.03);

        timeline.SetMotionEnabled(false);
        var paused = timeline.Sample(TimeSpan.FromMilliseconds(500), 0.5);
        Assert.Equal(beforePause.LineOffsetX, paused.LineOffsetX, 12);
        Assert.Equal(beforePause.LineOffsetY, paused.LineOffsetY, 12);
        Assert.Equal(beforePause.LineRotation, paused.LineRotation, 12);

        timeline.SetMotionEnabled(true);
        var resumed = timeline.Sample(TimeSpan.FromMilliseconds(500), 0);
        Assert.Equal(beforePause.LineOffsetX, resumed.LineOffsetX, 12);

        // A resumed frame moves at most by one sine step, never by a jump.
        var next = timeline.Sample(TimeSpan.FromMilliseconds(516), 0.016);
        Assert.True(
            Math.Abs(next.LineOffsetX - resumed.LineOffsetX) <= animation.FloatAmplitude * 0.6);
    }

    [StaFact]
    public void Motion_SingleSampleStepIsCappedAtSixtyMilliseconds()
    {
        var animation = CreateAnimation(floatAmplitude: 10);
        var plan = CreatePlan(2);
        var capped = CreateTimeline(plan, animation, motionAllowed: true, seed: 7);
        var reference = CreateTimeline(plan, animation, motionAllowed: true, seed: 7);

        var longStep = capped.Sample(Zero, 0.5);
        var shortStep = reference.Sample(Zero, 0.06);

        Assert.Equal(shortStep.LineOffsetX, longStep.LineOffsetX, 12);
        Assert.Equal(shortStep.LineOffsetY, longStep.LineOffsetY, 12);
        Assert.Equal(shortStep.LineRotation, longStep.LineRotation, 12);
    }

    [StaFact]
    public void FadeExit_ReachesZeroAndCompletesAfterTheDuration()
    {
        var timeline = CreateTimeline(CreatePlan(2));

        timeline.BeginExit(ExitEffect.Fade, 200, Zero);
        var mid = timeline.Sample(TimeSpan.FromMilliseconds(100), 0);
        Assert.Equal(0.75, mid.Opacity, 9);
        Assert.False(timeline.ExitCompleted(TimeSpan.FromMilliseconds(100)));

        var end = timeline.Sample(TimeSpan.FromMilliseconds(200), 0);
        Assert.Equal(0, end.Opacity, 9);
        Assert.True(timeline.ExitCompleted(TimeSpan.FromMilliseconds(200)));
    }

    [StaFact]
    public void FadeExit_UsesTheOldQuadraticEaseInCurve()
    {
        var timeline = CreateTimeline(CreatePlan(2));

        timeline.BeginExit(ExitEffect.Fade, 200, Zero);

        Assert.Equal(1, timeline.Sample(Zero, 0).Opacity, 9);
        Assert.Equal(0.75, timeline.Sample(TimeSpan.FromMilliseconds(100), 0).Opacity, 9);
        Assert.Equal(0, timeline.Sample(TimeSpan.FromMilliseconds(200), 0).Opacity, 9);
    }

    [StaFact]
    public void FadeExit_FreezesAmbientMotion()
    {
        var animation = CreateAnimation(floatAmplitude: 10);
        var timeline = CreateTimeline(CreatePlan(2), animation, motionAllowed: true, seed: 42);

        var before = timeline.Sample(Zero, 0.03);
        timeline.BeginExit(ExitEffect.Fade, 200, Zero);
        var first = timeline.Sample(TimeSpan.FromMilliseconds(100), 0.03);
        var later = timeline.Sample(TimeSpan.FromMilliseconds(200), 0.03);

        Assert.Equal(before.LineOffsetX, first.LineOffsetX, 12);
        Assert.Equal(before.LineOffsetY, first.LineOffsetY, 12);
        Assert.Equal(before.LineRotation, first.LineRotation, 12);
        Assert.Equal(first.LineOffsetX, later.LineOffsetX, 12);
        Assert.Equal(first.LineOffsetY, later.LineOffsetY, 12);
        Assert.Equal(first.LineRotation, later.LineRotation, 12);
    }

    [StaFact]
    public void FloatUpExit_MovesTheLineUpByTheScaledDistance()
    {
        var plan = CreatePlan(2, textureScale: 2);
        var timeline = CreateTimeline(plan);

        timeline.BeginExit(ExitEffect.FloatUp, 200, Zero);
        var mid = timeline.Sample(TimeSpan.FromMilliseconds(100), 0);
        Assert.Equal(-48 * plan.TextureScale * 0.75, mid.LineOffsetY, 9);

        var end = timeline.Sample(TimeSpan.FromMilliseconds(200), 0);
        Assert.Equal(-48 * plan.TextureScale, end.LineOffsetY, 9);
        Assert.Equal(0, end.Opacity, 9);
        Assert.True(timeline.ExitCompleted(TimeSpan.FromMilliseconds(200)));
    }

    [StaFact]
    public void ShrinkExit_EndsAtFifteenPercent()
    {
        var timeline = CreateTimeline(CreatePlan(2));

        timeline.BeginExit(ExitEffect.Shrink, 200, Zero);
        var mid = timeline.Sample(TimeSpan.FromMilliseconds(100), 0);
        Assert.Equal(1 - 0.85 * 0.75, mid.LineScale, 9);

        var end = timeline.Sample(TimeSpan.FromMilliseconds(200), 0);
        Assert.Equal(0.15, end.LineScale, 9);
        Assert.Equal(0, end.Opacity, 9);
        Assert.True(timeline.ExitCompleted(TimeSpan.FromMilliseconds(200)));
    }

    [StaFact]
    public void ScatterExit_EndsEveryGlyphAtItsScatteredState()
    {
        const double durationMs = 300;
        var plan = CreatePlan(3, textureScale: 2);
        var timeline = CreateTimeline(plan, seed: 123);

        timeline.BeginExit(ExitEffect.Scatter, 300, Zero);
        Assert.False(timeline.ExitCompleted(TimeSpan.FromMilliseconds(100)));

        var end = timeline.Sample(TimeSpan.FromSeconds(1), 0);
        Assert.True(timeline.ExitCompleted(TimeSpan.FromSeconds(1)));

        for (var i = 0; i < plan.Glyphs.Count; i++)
        {
            var glyph = end.Glyphs[i];
            Assert.Equal(0, glyph.Opacity, 9);
            Assert.Equal(0.55, glyph.Scale, 9);
            Assert.InRange(glyph.OffsetX, -55 * plan.TextureScale, 55 * plan.TextureScale);
            Assert.InRange(glyph.OffsetY, -40 * plan.TextureScale, 40 * plan.TextureScale);
            Assert.InRange(
                glyph.Rotation - plan.Glyphs[i].RestingRotation,
                -30,
                30);
            Assert.True(glyph.TransformOffset);
        }

        // Stagger can delay the last glyph by at most 80 ms plus the 40 ms tail.
        Assert.True(timeline.ExitCompleted(TimeSpan.FromMilliseconds(durationMs + 120)));
    }

    [StaFact]
    public void ReverseExit_FadesGlyphsInReverseOrder()
    {
        var plan = CreatePlan(3, textureScale: 2);
        var timeline = CreateTimeline(plan);

        timeline.BeginExit(ExitEffect.ReversePerCharacter, 300, Zero);
        var end = timeline.Sample(TimeSpan.FromSeconds(1), 0);

        Assert.True(timeline.ExitCompleted(TimeSpan.FromSeconds(1)));
        for (var i = 0; i < plan.Glyphs.Count; i++)
        {
            var glyph = end.Glyphs[i];
            Assert.Equal(0, glyph.Opacity, 9);
            Assert.Equal(0.7, glyph.Scale, 9);
            Assert.Equal(-8 * plan.TextureScale, glyph.OffsetY, 9);
            Assert.Equal(plan.Glyphs[i].RestingRotation, glyph.Rotation, 9);
            Assert.True(glyph.TransformOffset);
        }
    }

    [StaFact]
    public void ReverseExit_StaggersGlyphsFromTheLastToTheFirst()
    {
        // 3 glyphs over 300 ms give step = 300 / (3 * 2) = 50 ms. The last
        // glyph starts first (delay 0), the first glyph last (delay 100 ms), so
        // mid-exit the line is ordered and the first glyph has not started.
        var plan = CreatePlan(3);
        var timeline = CreateTimeline(plan);
        for (var i = 0; i < plan.Glyphs.Count; i++)
        {
            timeline.Pop(i, false, Zero);
        }

        timeline.BeginExit(ExitEffect.ReversePerCharacter, 300, Zero);
        var mid = timeline.Sample(TimeSpan.FromMilliseconds(60), 0);

        Assert.Equal(1, mid.Glyphs[0].Opacity, 9);
        Assert.True(mid.Glyphs[2].Opacity < 1);
        Assert.True(mid.Glyphs[0].Opacity > mid.Glyphs[1].Opacity);
        Assert.True(mid.Glyphs[1].Opacity > mid.Glyphs[2].Opacity);
    }

    [StaFact]
    public void DustExit_HidesTheLineImmediatelyAndCompletesAtTheCap()
    {
        var timeline = CreateTimeline(CreatePlan(2));

        timeline.BeginExit(ExitEffect.Dust, 600, Zero);

        Assert.Equal(0, timeline.Sample(Zero, 0).Opacity, 9);
        Assert.False(timeline.ExitCompleted(TimeSpan.FromSeconds(2.0)));
        Assert.True(timeline.ExitCompleted(TimeSpan.FromSeconds(2.1)));
    }

    [StaFact]
    public void DustExit_KeepsAmbientMotionRunning()
    {
        var animation = CreateAnimation(floatAmplitude: 10);
        var timeline = CreateTimeline(CreatePlan(2), animation, motionAllowed: true, seed: 42);

        timeline.BeginExit(ExitEffect.Dust, 600, Zero);
        var first = timeline.Sample(Zero, 0.03);
        var second = timeline.Sample(TimeSpan.FromMilliseconds(16), 0.03);

        Assert.NotEqual(first.LineOffsetX, second.LineOffsetX, 12);
    }

    [StaFact]
    public void Translation_FadesInOverThreeHundredMilliseconds()
    {
        var plan = CreatePlan(1, translationOpacity: 0.8);
        var timeline = CreateTimeline(plan);

        Assert.Equal(0, timeline.Sample(Zero, 0).TranslationOpacity, 12);

        timeline.ShowTranslation(Zero);
        var mid = timeline.Sample(TimeSpan.FromMilliseconds(150), 0);
        Assert.Equal(0.6, mid.TranslationOpacity, 9);

        var end = timeline.Sample(TimeSpan.FromMilliseconds(300), 0);
        Assert.Equal(0.8, end.TranslationOpacity, 9);
    }

    private static LineAnimationTimeline CreateTimeline(
        LineLayoutPlan plan,
        AnimationSettings? animation = null,
        bool motionAllowed = false,
        int seed = 1234) =>
        new(plan, animation ?? CreateAnimation(), motionAllowed, seed);

    private static LineLayoutPlan CreatePlan(
        int glyphCount,
        double textureScale = 1,
        double? translationOpacity = null)
    {
        var bitmap = BitmapSource.Create(
            1,
            1,
            96,
            96,
            PixelFormats.Pbgra32,
            null,
            new byte[4],
            4);
        var glyphs = new GlyphPlacement[glyphCount];
        for (var i = 0; i < glyphCount; i++)
        {
            glyphs[i] = new GlyphPlacement(
                i,
                bitmap,
                i * 10,
                0,
                i % 2 == 0 ? 2 : -3);
        }

        return new LineLayoutPlan(
            glyphs,
            translationOpacity is null ? null : bitmap,
            0,
            0,
            translationOpacity ?? 0,
            100,
            50,
            100,
            50,
            0,
            0,
            textureScale,
            Matrix3D.Identity,
            new Size(100, 50));
    }

    private static AnimationSettings CreateAnimation(
        double speed = 1,
        double floatAmplitude = 0,
        double shakeAmplitude = 0,
        MotionMode mode = MotionMode.WholeLine) => new(
        Elastic: true,
        Rotate: true,
        FlyIn: true,
        ColorGlow: false,
        Speed: speed,
        JitterPixels: 0,
        JitterDegrees: 0,
        FadeOutMs: 600,
        Perspective3D: false,
        PerspectiveYawMax: 0,
        PerspectivePitchMax: 0,
        PerspectiveRollMax: 0,
        PerspectiveStrength: 0,
        FloatAmplitude: floatAmplitude,
        FloatSpeed: 1,
        ShakeAmplitude: shakeAmplitude,
        Direction: PerspectiveDirection.Random,
        Mode: mode,
        Exit: ExitEffect.Fade);
}
