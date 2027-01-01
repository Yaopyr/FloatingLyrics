using System.Windows;
using System.Windows.Media.Media3D;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Lyrics;

namespace FloatingLyrics.App.Tests.Overlay;

/// <summary>
/// Locks down the pure timeline that replaces the WPF storyboards: pop timing,
/// the ambient float/shake step semantics, the six exits and the translation
/// fade. Scatter and reverse values are random, so only their seeded endpoints
/// and ranges are asserted. <see cref="LineAnimationTimeline.Sample"/> returns
/// a reused buffer, so tests snapshot scalar values before sampling again.
/// </summary>
public class LineAnimationTimelineTests
{
    private static readonly TimeSpan Zero = TimeSpan.Zero;
    private static readonly GlitchBurstEffect[] AllBurst = Enum.GetValues<GlitchBurstEffect>();
    private static readonly GlitchPersistentEffect[] AllPersistent = Enum.GetValues<GlitchPersistentEffect>();

    [StaFact]
    public void Pop_EntryOverlay_KeepsGlyphVisibleAtFullOpacity()
    {
        var timeline = CreateTimeline(CreatePlan(1));

        timeline.Pop(0, true, Zero);
        var glyph = timeline.Sample(Zero, 0).Glyphs[0];

        Assert.Equal(1, glyph.Opacity, 9);
        Assert.True(glyph.Visible);
    }

    [StaFact]
    public void Pop_Midway_BounceTransform_OpacityStaysFull()
    {
        var timeline = CreateTimeline(CreatePlan(1));

        timeline.Pop(0, true, Zero);
        var glyph = timeline.Sample(TimeSpan.FromMilliseconds(120), 0).Glyphs[0];

        Assert.Equal(1, glyph.Opacity, 9);
        Assert.True(glyph.Visible);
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
        var beforeOpacity = before.Glyphs[0].Opacity;
        var beforeScale = before.Glyphs[0].Scale;
        var beforeRotation = before.Glyphs[0].Rotation;

        timeline.Pop(0, true, TimeSpan.FromMilliseconds(300));
        var after = timeline.Sample(TimeSpan.FromMilliseconds(300), 0);

        Assert.Equal(beforeOpacity, after.Glyphs[0].Opacity, 12);
        Assert.Equal(beforeScale, after.Glyphs[0].Scale, 12);
        Assert.Equal(beforeRotation, after.Glyphs[0].Rotation, 12);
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
        var beforeX = beforePause.LineOffsetX;
        var beforeY = beforePause.LineOffsetY;
        var beforeRotation = beforePause.LineRotation;

        timeline.SetMotionEnabled(false);
        var paused = timeline.Sample(TimeSpan.FromMilliseconds(500), 0.5);
        Assert.Equal(beforeX, paused.LineOffsetX, 12);
        Assert.Equal(beforeY, paused.LineOffsetY, 12);
        Assert.Equal(beforeRotation, paused.LineRotation, 12);

        timeline.SetMotionEnabled(true);
        var resumed = timeline.Sample(TimeSpan.FromMilliseconds(500), 0);
        var resumedX = resumed.LineOffsetX;
        Assert.Equal(beforeX, resumedX, 12);

        // A resumed frame moves at most by one sine step, never by a jump.
        var next = timeline.Sample(TimeSpan.FromMilliseconds(516), 0.016);
        Assert.True(Math.Abs(next.LineOffsetX - resumedX) <= animation.FloatAmplitude * 0.6);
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
        var midOpacity = mid.Opacity;
        Assert.Equal(0.75, midOpacity, 9);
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
        var beforeX = before.LineOffsetX;
        var beforeY = before.LineOffsetY;
        var beforeRotation = before.LineRotation;

        timeline.BeginExit(ExitEffect.Fade, 200, Zero);
        var first = timeline.Sample(TimeSpan.FromMilliseconds(100), 0.03);
        var firstX = first.LineOffsetX;
        var firstY = first.LineOffsetY;
        var firstRotation = first.LineRotation;

        var later = timeline.Sample(TimeSpan.FromMilliseconds(200), 0.03);

        Assert.Equal(beforeX, firstX, 12);
        Assert.Equal(beforeY, firstY, 12);
        Assert.Equal(beforeRotation, firstRotation, 12);
        Assert.Equal(firstX, later.LineOffsetX, 12);
        Assert.Equal(firstY, later.LineOffsetY, 12);
        Assert.Equal(firstRotation, later.LineRotation, 12);
    }

    [StaFact]
    public void FloatUpExit_MovesTheLineUpByTheScaledDistance()
    {
        var plan = CreatePlan(2, textureScale: 2);
        var timeline = CreateTimeline(plan);

        timeline.BeginExit(ExitEffect.FloatUp, 200, Zero);
        var mid = timeline.Sample(TimeSpan.FromMilliseconds(100), 0);
        var midY = mid.LineOffsetY;
        Assert.Equal(-48 * plan.TextureScale * 0.75, midY, 9);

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
        var midScale = mid.LineScale;
        Assert.Equal(1 - 0.85 * 0.75, midScale, 9);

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
        var firstX = first.LineOffsetX;
        var second = timeline.Sample(TimeSpan.FromMilliseconds(16), 0.03);

        Assert.NotEqual(firstX, second.LineOffsetX, 12);
    }

    [StaFact]
    public void GlitchRgbSplitExit_RampsSplitAndJoltsTheLine()
    {
        var timeline = CreateTimeline(CreatePlan(2));

        timeline.BeginExit(ExitEffect.GlitchRgbSplit, 200, Zero);
        Assert.Equal(0, timeline.Sample(Zero, 0).Glitch.RgbSplitDip, 9);

        var mid = timeline.Sample(TimeSpan.FromMilliseconds(100), 0);
        Assert.Equal(10, mid.Glitch.RgbSplitDip, 9);
        Assert.Equal(0, mid.Glitch.SliceShiftDip, 9);
        Assert.Equal(0, mid.Glitch.StaticAmount, 9);
        Assert.InRange(Math.Abs(mid.Glitch.LineShiftDip), 2, 6);
        Assert.Equal(1 - 0.1 / 0.6, mid.Opacity, 6);

        timeline.Sample(TimeSpan.FromMilliseconds(201), 0);
        Assert.True(timeline.ExitCompleted(TimeSpan.FromMilliseconds(201)));
        Assert.False(timeline.Sample(TimeSpan.FromMilliseconds(201), 0).Glitch.Active);
    }

    [StaFact]
    public void GlitchSliceExit_GrowsSliceShiftAndHoldsOpacityThenFades()
    {
        var timeline = CreateTimeline(CreatePlan(2));

        timeline.BeginExit(ExitEffect.GlitchSlice, 200, Zero);

        var quarter = timeline.Sample(TimeSpan.FromMilliseconds(50), 0);
        Assert.Equal(4, quarter.Glitch.SliceShiftDip, 9);
        Assert.Equal(1, quarter.Opacity, 9);

        var end = timeline.Sample(TimeSpan.FromMilliseconds(200), 0);
        Assert.Equal(0, end.Opacity, 9);
        Assert.True(timeline.ExitCompleted(TimeSpan.FromMilliseconds(200)));
        Assert.False(timeline.Sample(TimeSpan.FromMilliseconds(201), 0).Glitch.Active);
    }

    [StaFact]
    public void GlitchStaticExit_RampsNoiseAndFadesTheWholeLine()
    {
        var timeline = CreateTimeline(CreatePlan(2));

        timeline.BeginExit(ExitEffect.GlitchStatic, 200, Zero);

        var mid = timeline.Sample(TimeSpan.FromMilliseconds(70), 0);
        Assert.Equal(0.85 * 0.5, mid.Glitch.StaticAmount, 6);
        Assert.Equal(0.65, mid.Opacity, 6);

        var end = timeline.Sample(TimeSpan.FromMilliseconds(200), 0);
        Assert.Equal(0, end.Opacity, 9);
        Assert.Equal(0.85, end.Glitch.StaticAmount, 6);
        Assert.False(timeline.Sample(TimeSpan.FromMilliseconds(201), 0).Glitch.Active);
    }

    [StaFact]
    public void FadeExit_LeavesGlitchInactive()
    {
        var timeline = CreateTimeline(CreatePlan(2));

        timeline.BeginExit(ExitEffect.Fade, 200, Zero);

        Assert.False(timeline.Sample(TimeSpan.FromMilliseconds(100), 0).Glitch.Active);
    }

    [StaFact]
    public void PersistentGlitch_ProvidesLightParametersEveryFrame()
    {
        var animation = CreateAnimation(glitchPersistent: AllPersistent, glitchIntensity: 1);
        var timeline = CreateTimeline(CreatePlan(2), animation, motionAllowed: true, seed: 42);

        var sample = timeline.Sample(Zero, 0.016);

        Assert.Equal(1.2, sample.Glitch.RgbSplitDip, 9);
        Assert.Equal(0.18, sample.Glitch.ScanlineAmount, 9);
        Assert.Equal(0.02, sample.Glitch.StaticAmount, 9);
        Assert.Equal(0, sample.Glitch.SliceShiftDip, 9);
        Assert.Equal(1, sample.Glitch.Opacity, 9);
        Assert.True(timeline.HasActiveFrame);
    }

    [StaFact]
    public void PersistentGlitch_ZeroIntensityDoesNotKeepTheFrameLoopAlive()
    {
        var timeline = CreateTimeline(
            CreatePlan(2),
            CreateAnimation(glitchPersistent: AllPersistent, glitchIntensity: 0),
            motionAllowed: true,
            seed: 42);

        var sample = timeline.Sample(Zero, 0.016);

        Assert.False(sample.Glitch.Active);
        Assert.False(timeline.HasActiveFrame);
    }

    [StaFact]
    public void PersistentAndBurstGlitch_StackTheirParameters()
    {
        var animation = CreateAnimation(
            glitchBurst: AllBurst,
            glitchPersistent: AllPersistent,
            glitchIntensity: 1,
            glitchIntervalSeconds: 3);
        var timeline = CreateTimeline(CreatePlan(2), animation, motionAllowed: true, seed: 7);

        var first = timeline.Sample(Zero, 0.016);
        Assert.Equal(1.2, first.Glitch.RgbSplitDip, 9);
        Assert.Equal(0.18, first.Glitch.ScanlineAmount, 9);
        Assert.Equal(0.02, first.Glitch.StaticAmount, 9);
        Assert.Equal(0, first.Glitch.SliceShiftDip, 9);
        Assert.Equal(1, first.Glitch.Opacity, 9);

        var now = Zero;
        var sawBurst = false;
        for (var i = 0; i < 400; i++)
        {
            now += TimeSpan.FromMilliseconds(16);
            var glitch = timeline.Sample(now, 0.016).Glitch;
            if (glitch.SliceShiftDip > 0)
            {
                // The burst adds on top of the persistent texture instead of
                // replacing it.
                Assert.True(glitch.RgbSplitDip > 1.2);
                Assert.True(glitch.StaticAmount > 0.02);
                Assert.NotEqual(0, glitch.LineShiftDip);
                Assert.True(glitch.Opacity < 1);
                sawBurst = true;
                break;
            }
        }

        Assert.True(sawBurst);
    }

    [StaFact]
    public void GlitchDisabled_StaysInactiveAndDoesNotKeepTheFrameLoopAlive()
    {
        var timeline = CreateTimeline(CreatePlan(2), CreateAnimation(), motionAllowed: true, seed: 42);

        var sample = timeline.Sample(TimeSpan.FromMilliseconds(500), 0.016);

        Assert.False(sample.Glitch.Active);
        Assert.False(timeline.HasActiveFrame);
    }

    [StaFact]
    public void BurstGlitch_FiresWithinTheIntervalAndClearsAfterwards()
    {
        var animation = CreateAnimation(
            glitchBurst: AllBurst,
            glitchIntensity: 1,
            glitchIntervalSeconds: 3);
        var timeline = CreateTimeline(CreatePlan(2), animation, motionAllowed: true, seed: 7);

        var now = Zero;
        var sawBurst = false;
        for (var i = 0; i < 400; i++)
        {
            now += TimeSpan.FromMilliseconds(16);
            var glitch = timeline.Sample(now, 0.016).Glitch;
            if (glitch.SliceShiftDip > 0 || Math.Abs(glitch.LineShiftDip) > 0)
            {
                sawBurst = true;
                break;
            }
        }

        Assert.True(sawBurst);

        now += TimeSpan.FromMilliseconds(400);
        Assert.False(timeline.Sample(now, 0.016).Glitch.Active);
    }

    [StaFact]
    public void BurstGlitch_PausesWithMotion()
    {
        var animation = CreateAnimation(
            glitchBurst: AllBurst,
            glitchIntensity: 1,
            glitchIntervalSeconds: 3);
        var timeline = CreateTimeline(CreatePlan(2), animation, motionAllowed: true, seed: 7);

        timeline.SetMotionEnabled(false);

        for (var i = 0; i < 400; i++)
        {
            var sample = timeline.Sample(TimeSpan.FromMilliseconds(i * 16), 0.016);
            Assert.False(sample.Glitch.Active);
        }
    }

    [StaFact]
    public void BurstGlitch_ResumeDoesNotBurstImmediatelyAndFiresAgain()
    {
        var animation = CreateAnimation(
            glitchBurst: AllBurst,
            glitchIntensity: 1,
            glitchIntervalSeconds: 3);
        var timeline = CreateTimeline(CreatePlan(2), animation, motionAllowed: true, seed: 7);

        var now = Zero;
        var sawBurst = false;
        for (var i = 0; i < 400; i++)
        {
            now += TimeSpan.FromMilliseconds(16);
            var glitch = timeline.Sample(now, 0.016).Glitch;
            if (glitch.SliceShiftDip > 0 || glitch.LineShiftDip != 0)
            {
                sawBurst = true;
                break;
            }
        }

        Assert.True(sawBurst);

        timeline.SetMotionEnabled(false);
        for (var i = 0; i < 400; i++)
        {
            now += TimeSpan.FromMilliseconds(16);
            Assert.False(timeline.Sample(now, 0.016).Glitch.Active);
        }

        timeline.SetMotionEnabled(true);
        now += TimeSpan.FromMilliseconds(16);
        Assert.False(timeline.Sample(now, 0.016).Glitch.Active);

        var firedAgain = false;
        for (var i = 0; i < 400; i++)
        {
            now += TimeSpan.FromMilliseconds(16);
            var glitch = timeline.Sample(now, 0.016).Glitch;
            if (glitch.SliceShiftDip > 0 || glitch.LineShiftDip != 0)
            {
                firedAgain = true;
                break;
            }
        }

        Assert.True(firedAgain);
    }

    [StaFact]
    public void BurstGlitch_IsDeterministicForTheSameSeed()
    {
        var animation = CreateAnimation(
            floatAmplitude: 0,
            shakeAmplitude: 0,
            glitchBurst: AllBurst,
            glitchIntensity: 1,
            glitchIntervalSeconds: 3);
        var first = CreateTimeline(CreatePlan(2), animation, motionAllowed: true, seed: 7);
        var second = CreateTimeline(CreatePlan(2), animation, motionAllowed: true, seed: 7);
        var different = CreateTimeline(CreatePlan(2), animation, motionAllowed: true, seed: 8);

        var differs = false;
        var now = Zero;
        for (var i = 0; i < 200; i++)
        {
            now += TimeSpan.FromMilliseconds(16);
            var a = first.Sample(now, 0.016).Glitch;
            var b = second.Sample(now, 0.016).Glitch;
            var c = different.Sample(now, 0.016).Glitch;

            Assert.Equal(a.SliceShiftDip, b.SliceShiftDip, 12);
            Assert.Equal(a.LineShiftDip, b.LineShiftDip, 12);
            Assert.Equal(a.Seed, b.Seed);

            if (c.LineShiftDip != a.LineShiftDip || c.Seed != a.Seed)
            {
                differs = true;
            }
        }

        Assert.True(differs);
    }

    [StaFact]
    public void GlitchBurst_LeavesThePopRandomStreamUntouched()
    {
        var burstAnimation = CreateAnimation(
            glitchBurst: AllBurst,
            glitchIntensity: 1,
            glitchIntervalSeconds: 3);
        var withBurst = CreateTimeline(
            CreatePlan(2), burstAnimation, motionAllowed: true, seed: 7);
        var withoutBurst = CreateTimeline(
            CreatePlan(2), CreateAnimation(), motionAllowed: true, seed: 7);

        // Sampling a burst timeline reschedules bursts; that must not advance
        // the shared stream that picks the pop kind and the fly-in direction.
        var now = Zero;
        for (var i = 0; i < 400; i++)
        {
            now += TimeSpan.FromMilliseconds(16);
            withBurst.Sample(now, 0.016);
        }

        withBurst.Pop(0, true, now);
        withoutBurst.Pop(0, true, Zero);

        var popped = withBurst.Sample(now + TimeSpan.FromMilliseconds(100), 0).Glyphs[0];
        var expected = withoutBurst.Sample(TimeSpan.FromMilliseconds(100), 0).Glyphs[0];

        Assert.Equal(expected.Opacity, popped.Opacity, 9);
        Assert.Equal(expected.Scale, popped.Scale, 9);
        Assert.Equal(expected.Rotation, popped.Rotation, 9);
        Assert.Equal(expected.OffsetX, popped.OffsetX, 9);
        Assert.Equal(expected.OffsetY, popped.OffsetY, 9);
    }

    [StaFact]
    public void GlitchBurst_LeavesTheScatterExitRandomStreamUntouched()
    {
        var burstAnimation = CreateAnimation(
            glitchBurst: AllBurst,
            glitchIntensity: 1,
            glitchIntervalSeconds: 3);
        var withBurst = CreateTimeline(
            CreatePlan(3, textureScale: 2), burstAnimation, motionAllowed: true, seed: 7);
        var withoutBurst = CreateTimeline(
            CreatePlan(3, textureScale: 2), CreateAnimation(), motionAllowed: true, seed: 7);

        var now = Zero;
        for (var i = 0; i < 400; i++)
        {
            now += TimeSpan.FromMilliseconds(16);
            withBurst.Sample(now, 0.016);
        }

        withBurst.BeginExit(ExitEffect.Scatter, 300, now);
        withoutBurst.BeginExit(ExitEffect.Scatter, 300, Zero);

        var scattered = withBurst.Sample(now + TimeSpan.FromSeconds(1), 0).Glyphs;
        var expected = withoutBurst.Sample(TimeSpan.FromSeconds(1), 0).Glyphs;

        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i].OffsetX, scattered[i].OffsetX, 9);
            Assert.Equal(expected[i].OffsetY, scattered[i].OffsetY, 9);
            Assert.Equal(expected[i].Rotation, scattered[i].Rotation, 9);
            Assert.Equal(expected[i].Scale, scattered[i].Scale, 9);
            Assert.Equal(expected[i].Opacity, scattered[i].Opacity, 9);
        }
    }

    [StaFact]
    public void GlitchBurst_OnlySelectedComponentAppears()
    {
        var animation = CreateAnimation(
            glitchBurst: [GlitchBurstEffect.Slice], glitchIntensity: 1, glitchIntervalSeconds: 3);
        var timeline = CreateTimeline(CreatePlan(2), animation, motionAllowed: true, seed: 7);

        var now = Zero;
        for (var i = 0; i < 260; i++)
        {
            now += TimeSpan.FromMilliseconds(16);
            var glitch = timeline.Sample(now, 0.016).Glitch;
            if (!glitch.Active)
            {
                continue;
            }

            Assert.True(glitch.SliceShiftDip > 0);
            Assert.Equal(0, glitch.RgbSplitDip);
            Assert.Equal(0, glitch.StaticAmount);
            Assert.Equal(0, glitch.LineShiftDip);
            Assert.Equal(1, glitch.Opacity);
            return;
        }

        Assert.Fail("no burst observed");
    }

    [StaFact]
    public void GlitchPersistent_OnlySelectedComponentAppears()
    {
        var animation = CreateAnimation(
            glitchPersistent: [GlitchPersistentEffect.Scanline], glitchIntensity: 1);
        var timeline = CreateTimeline(CreatePlan(2), animation, motionAllowed: true, seed: 7);

        var glitch = timeline.Sample(TimeSpan.FromMilliseconds(16), 0.016).Glitch;

        Assert.True(glitch.ScanlineAmount > 0);
        Assert.Equal(0, glitch.RgbSplitDip);
        Assert.Equal(0, glitch.StaticAmount);
    }

    [StaFact]
    public void Glitch_EmptySelectionProducesNoFrame()
    {
        var timeline = CreateTimeline(CreatePlan(2), CreateAnimation(), motionAllowed: true, seed: 7);

        Assert.Equal(GlitchFrame.None, timeline.Sample(TimeSpan.FromSeconds(1), 0).Glitch);
    }

    [StaFact]
    public void Translation_FadesInOverThreeHundredMilliseconds()
    {
        var plan = CreatePlan(1, translationOpacity: 0.8);
        var timeline = CreateTimeline(plan);

        Assert.Equal(0, timeline.Sample(Zero, 0).TranslationOpacity, 12);

        timeline.ShowTranslation(Zero);
        var mid = timeline.Sample(TimeSpan.FromMilliseconds(150), 0);
        var midOpacity = mid.TranslationOpacity;
        Assert.Equal(0.6, midOpacity, 9);

        var end = timeline.Sample(TimeSpan.FromMilliseconds(300), 0);
        Assert.Equal(0.8, end.TranslationOpacity, 9);
    }

    [StaFact]
    public void FrameVersion_AdvancesOnMutatorsButNotOnRepeatedSamples()
    {
        var timeline = CreateTimeline(CreatePlan(2));
        var start = timeline.FrameVersion;

        timeline.Sample(Zero, 0);
        timeline.Sample(TimeSpan.FromMilliseconds(16), 0.016);
        Assert.Equal(start, timeline.FrameVersion);

        timeline.Pop(0, true, Zero);
        Assert.True(timeline.FrameVersion > start);
        var afterPop = timeline.FrameVersion;

        timeline.Sample(Zero, 0);
        Assert.Equal(afterPop, timeline.FrameVersion);

        // A plan without a translation makes ShowTranslation a no-op.
        timeline.ShowTranslation(Zero);
        Assert.Equal(afterPop, timeline.FrameVersion);

        // A pop for a glyph that is not part of the plan installs nothing.
        timeline.Pop(99, true, Zero);
        Assert.Equal(afterPop, timeline.FrameVersion);

        var withTranslation = CreateTimeline(CreatePlan(1, translationOpacity: 0.8));
        var beforeTranslation = withTranslation.FrameVersion;
        withTranslation.ShowTranslation(Zero);
        Assert.True(withTranslation.FrameVersion > beforeTranslation);

        var motion = CreateTimeline(
            CreatePlan(2),
            CreateAnimation(floatAmplitude: 10),
            motionAllowed: true,
            seed: 42);
        var beforeDisable = motion.FrameVersion;
        motion.SetMotionEnabled(false);
        Assert.True(motion.FrameVersion > beforeDisable);

        var afterDisable = motion.FrameVersion;
        motion.SetMotionEnabled(false);
        Assert.Equal(afterDisable, motion.FrameVersion);

        motion.SetMotionEnabled(true);
        Assert.True(motion.FrameVersion > afterDisable);

        var beforeExit = motion.FrameVersion;
        motion.BeginExit(ExitEffect.Fade, 200, Zero);
        Assert.True(motion.FrameVersion > beforeExit);

        // A timeline without controllable motion ignores SetMotionEnabled.
        var still = CreateTimeline(CreatePlan(1));
        var stillVersion = still.FrameVersion;
        still.SetMotionEnabled(false);
        still.SetMotionEnabled(true);
        Assert.Equal(stillVersion, still.FrameVersion);
    }

    [StaFact]
    public void HasActiveFrame_TracksMotionAndSettlesAtRest()
    {
        // A static pop only needs the one frame that reveals it.
        var still = CreateTimeline(CreatePlan(1));
        still.Pop(0, false, Zero);
        Assert.True(still.HasActiveFrame);
        still.Sample(Zero, 0);
        Assert.False(still.HasActiveFrame);

        // Float keeps sampling until it is switched off.
        var floatTimeline = CreateTimeline(
            CreatePlan(1),
            CreateAnimation(floatAmplitude: 10),
            motionAllowed: true,
            seed: 42);
        floatTimeline.Pop(0, false, Zero);
        Assert.True(floatTimeline.HasActiveFrame);

        var floatSample = floatTimeline.Sample(Zero, 0.016);
        Assert.True(floatSample.Glyphs[0].Visible);
        Assert.True(floatTimeline.HasActiveFrame);

        floatTimeline.SetMotionEnabled(false);
        floatTimeline.Sample(TimeSpan.FromMilliseconds(16), 0.016);
        Assert.False(floatTimeline.HasActiveFrame);

        // Shake alone also counts as motion.
        var shakeTimeline = CreateTimeline(
            CreatePlan(1),
            CreateAnimation(shakeAmplitude: 4),
            motionAllowed: true,
            seed: 7);
        shakeTimeline.Sample(Zero, 0.016);
        Assert.True(shakeTimeline.HasActiveFrame);

        // An animated pop stays active until its duration passes.
        var popTimeline = CreateTimeline(CreatePlan(1));
        popTimeline.Pop(0, true, Zero);
        popTimeline.Sample(Zero, 0);
        Assert.True(popTimeline.HasActiveFrame);
        popTimeline.Sample(TimeSpan.FromMilliseconds(420), 0);
        Assert.False(popTimeline.HasActiveFrame);

        // The translation fade and the exit are active until they finish too.
        var translationTimeline = CreateTimeline(CreatePlan(1, translationOpacity: 0.8));
        translationTimeline.ShowTranslation(Zero);
        translationTimeline.Sample(Zero, 0);
        Assert.True(translationTimeline.HasActiveFrame);
        translationTimeline.Sample(TimeSpan.FromMilliseconds(300), 0);
        Assert.False(translationTimeline.HasActiveFrame);

        var exitTimeline = CreateTimeline(CreatePlan(1));
        exitTimeline.Pop(0, false, Zero);
        exitTimeline.Sample(Zero, 0);
        exitTimeline.BeginExit(ExitEffect.Fade, 200, Zero);
        Assert.True(exitTimeline.HasActiveFrame);
        exitTimeline.Sample(TimeSpan.FromMilliseconds(200), 0);
        Assert.False(exitTimeline.HasActiveFrame);
    }

    [StaFact]
    public void Pop_WithAudioEnergy_AppliesAndKeepsGlyphScale()
    {
        var source = new FakeEnergySource { Snapshot = new(1, 1, true) };
        var timeline = CreateMusicTimeline(CreatePlan(1), source, intensity: 0.2);

        timeline.Pop(0, true, Zero);
        var first = timeline.Sample(TimeSpan.FromMilliseconds(420), 0).Glyphs[0].Scale;
        source.Snapshot = new(0, 0, true);
        var later = timeline.Sample(TimeSpan.FromMilliseconds(1000), 0).Glyphs[0].Scale;

        Assert.Equal(1.2, first, 9);
        Assert.Equal(1.2, later, 9);
    }

    [StaFact]
    public void StaticPop_DoesNotApplyAudioEnergy()
    {
        var source = new FakeEnergySource { Snapshot = new(1, 1, true) };
        var timeline = CreateMusicTimeline(CreatePlan(1), source, intensity: 0.2);

        timeline.Pop(0, false, Zero);

        Assert.Equal(1, timeline.Sample(Zero, 0).Glyphs[0].Scale, 9);
    }

    [StaFact]
    public void LineScale_FollowsPunchAndClampsToMax()
    {
        var source = new FakeEnergySource { Snapshot = new(1, 1, true) };
        var timeline = CreateMusicTimeline(CreatePlan(1), source, intensity: 0.3, maxLineScale: 1.1);
        timeline.Pop(0, false, Zero);

        for (var i = 0; i < 20; i++)
        {
            timeline.Sample(TimeSpan.FromMilliseconds(i * 60), 0.06);
        }

        var loud = timeline.Sample(TimeSpan.FromMilliseconds(1200), 0.06).LineScale;
        Assert.Equal(1.1, loud, 3);

        source.Snapshot = new(0, 0, true);
        for (var i = 0; i < 30; i++)
        {
            timeline.Sample(TimeSpan.FromMilliseconds(1260 + i * 60), 0.06);
        }

        var quiet = timeline.Sample(TimeSpan.FromMilliseconds(3500), 0.06).LineScale;
        Assert.Equal(1.0, quiet, 3);
    }

    [StaFact]
    public void MusicReactiveDisabled_KeepsBaseScales()
    {
        var source = new FakeEnergySource { Snapshot = new(1, 1, true) };
        var timeline = CreateMusicTimeline(
            CreatePlan(1),
            source,
            enabled: false,
            intensity: 0.3,
            maxLineScale: 1.3);
        timeline.Pop(0, true, Zero);

        var sample = timeline.Sample(TimeSpan.FromMilliseconds(420), 0);

        Assert.Equal(1, sample.Glyphs[0].Scale, 9);
        Assert.Equal(1, sample.LineScale, 9);
    }

    [StaFact]
    public void NoAudio_UsesFallbackPulseOnPopAndDecays()
    {
        var source = new FakeEnergySource { Snapshot = MusicEnergySnapshot.Unavailable };
        var timeline = CreateMusicTimeline(CreatePlan(1), source, intensity: 0.3);
        timeline.Pop(0, true, Zero);

        var peak = 0.0;
        for (var i = 0; i < 10; i++)
        {
            peak = Math.Max(
                peak,
                timeline.Sample(TimeSpan.FromMilliseconds(i * 60), 0.06).LineScale);
        }

        Assert.True(peak > 1.05, $"Peak was {peak}");

        for (var i = 0; i < 40; i++)
        {
            timeline.Sample(TimeSpan.FromMilliseconds(600 + i * 60), 0.06);
        }

        Assert.Equal(1.0, timeline.Sample(TimeSpan.FromMilliseconds(3100), 0.06).LineScale, 3);
    }

    [StaFact]
    public void SyntheticPreview_WithoutAudio_ProducesPeriodicPulse()
    {
        var source = new FakeEnergySource { Snapshot = MusicEnergySnapshot.Unavailable };
        var timeline = CreateMusicTimeline(
            CreatePlan(1),
            source,
            intensity: 0.2,
            syntheticPreview: true);
        timeline.Pop(0, false, Zero);

        var before = 0.0;
        for (var i = 0; i < 8; i++)
        {
            before = Math.Max(
                before,
                timeline.Sample(TimeSpan.FromMilliseconds(i * 50), 0.05).LineScale);
        }

        var after = 0.0;
        for (var i = 8; i < 20; i++)
        {
            after = Math.Max(
                after,
                timeline.Sample(TimeSpan.FromMilliseconds(i * 50), 0.05).LineScale);
        }

        Assert.True(before < 1.01, $"Before pulse was {before}");
        Assert.True(after > 1.1, $"After pulse was {after}");
    }

    [StaFact]
    public void AudioReturning_ReplacesFallbackPulse()
    {
        var source = new FakeEnergySource { Snapshot = MusicEnergySnapshot.Unavailable };
        var timeline = CreateMusicTimeline(CreatePlan(1), source, intensity: 0.3);
        timeline.Pop(0, true, Zero);
        for (var i = 0; i < 5; i++)
        {
            timeline.Sample(TimeSpan.FromMilliseconds(i * 60), 0.06);
        }

        source.Snapshot = new(0, 0, true);
        for (var i = 0; i < 30; i++)
        {
            timeline.Sample(TimeSpan.FromMilliseconds(300 + i * 60), 0.06);
        }

        Assert.Equal(1.0, timeline.Sample(TimeSpan.FromMilliseconds(2200), 0.06).LineScale, 3);
    }

    [StaFact]
    public void HasActiveFrame_StaysTrueWhileMusicReactiveEnabled()
    {
        var source = new FakeEnergySource { Snapshot = new(0, 0, true) };
        var timeline = CreateMusicTimeline(CreatePlan(1), source, intensity: 0.1);
        timeline.Pop(0, false, Zero);

        timeline.Sample(Zero, 0);

        Assert.True(timeline.HasActiveFrame);
    }

    [StaFact]
    public void SetLineProgress_FillsFollowUnitSingingWindows()
    {
        var line = new LyricLine(
            TimeSpan.Zero,
            TimeSpan.FromSeconds(4),
            "AB C",
            null,
            [
                new LyricUnit("AB", TimeSpan.Zero, false, TimeSpan.FromSeconds(2)),
                new LyricUnit("C", TimeSpan.FromSeconds(2), false, TimeSpan.FromSeconds(4)),
            ]);
        var timeline = CreateTimeline(CreatePlan(2));

        timeline.SetLineProgress(line, TimeSpan.FromSeconds(1));
        var first = timeline.Sample(Zero, 0).Glyphs;
        Assert.Equal(0.5, first[0].Fill, 9);
        Assert.Equal(0, first[1].Fill, 9);

        timeline.SetLineProgress(line, TimeSpan.FromSeconds(3));
        var second = timeline.Sample(Zero, 0).Glyphs;
        Assert.Equal(1, second[0].Fill, 9);
        Assert.Equal(0.5, second[1].Fill, 9);
    }

    [StaFact]
    public void SetLineProgress_NullPosition_ShowsWholeLineAtFullFill()
    {
        // ADR-0010: with no usable playback position the whole line shows at
        // normal brightness instead of holding every glyph hidden.
        var timeline = CreateTimeline(CreatePlan(2));

        timeline.SetLineProgress(null, null);
        var glyphs = timeline.Sample(Zero, 0).Glyphs;

        Assert.All(glyphs, glyph => Assert.Equal(1, glyph.Fill, 9));
    }

    [StaFact]
    public void SetLineProgress_NullPosition_ShowsWholeLineEvenWhenWipeOn()
    {
        var line = new LyricLine(
            TimeSpan.Zero,
            TimeSpan.FromSeconds(4),
            "AB",
            null,
            [new LyricUnit("AB", TimeSpan.Zero, false, TimeSpan.FromSeconds(4))]);
        var timeline = CreateTimeline(CreatePlan(1), wordWipeEnabled: true);

        timeline.SetLineProgress(line, null);
        var glyph = timeline.Sample(Zero, 0).Glyphs[0];

        Assert.Equal(1, glyph.Fill, 9);
        Assert.True(glyph.Visible);
    }

    [StaFact]
    public void WordWipeDisabled_UnpoppedGlyph_RemainsHiddenUntilItsUnitPops()
    {
        var timeline = CreateTimeline(CreatePlan(1), wordWipeEnabled: false);

        var glyph = timeline.Sample(Zero, 0).Glyphs[0];

        Assert.False(glyph.Visible);
        Assert.Equal(0, glyph.Opacity, 9);
    }

    [StaFact]
    public void WordWipeDisabled_PoppedGlyph_AppearsWholeAtFullFill()
    {
        var timeline = CreateTimeline(CreatePlan(1), wordWipeEnabled: false);

        timeline.Pop(0, false, Zero);
        var glyph = timeline.Sample(Zero, 0).Glyphs[0];

        Assert.True(glyph.Visible);
        Assert.Equal(1, glyph.Opacity, 9);
        Assert.Equal(1, glyph.Fill, 9);
    }

    [StaFact]
    public void WordWipeDisabled_PositionChange_DoesNotHoldTheFrameLoop()
    {
        var line = new LyricLine(
            TimeSpan.Zero,
            TimeSpan.FromSeconds(4),
            "AB",
            null,
            [new LyricUnit("AB", TimeSpan.Zero, false, TimeSpan.FromSeconds(4))]);
        var timeline = CreateTimeline(CreatePlan(1), wordWipeEnabled: false);
        timeline.Pop(0, false, Zero);

        timeline.SetLineProgress(line, TimeSpan.Zero);
        timeline.Sample(Zero, 0);
        timeline.SetLineProgress(line, TimeSpan.FromSeconds(2));
        timeline.Sample(TimeSpan.FromSeconds(2), 0);

        Assert.False(timeline.HasActiveFrame);
    }

    [StaFact]
    public void HasActiveFrame_WipeInProgress_KeepsTheFrameLoopAlive()
    {
        var line = new LyricLine(
            TimeSpan.Zero,
            TimeSpan.FromSeconds(4),
            "AB",
            null,
            [new LyricUnit("AB", TimeSpan.Zero, false, TimeSpan.FromSeconds(4))]);
        var timeline = CreateTimeline(CreatePlan(1));

        timeline.SetLineProgress(line, TimeSpan.FromSeconds(2));
        timeline.Sample(Zero, 0);
        Assert.True(timeline.HasActiveFrame);

        timeline.SetLineProgress(line, TimeSpan.FromSeconds(4));
        timeline.Sample(Zero, 0);
        Assert.False(timeline.HasActiveFrame);
    }

    [StaFact]
    public void HasActiveFrame_StaticPosition_DoesNotKeepWipeLoopAlive()
    {
        var line = new LyricLine(
            TimeSpan.Zero,
            TimeSpan.FromSeconds(4),
            "AB",
            null,
            [new LyricUnit("AB", TimeSpan.Zero, false, TimeSpan.FromSeconds(4))]);
        var timeline = CreateTimeline(CreatePlan(1));

        timeline.SetLineProgress(line, TimeSpan.FromSeconds(2));
        timeline.Sample(Zero, 0);
        Assert.True(timeline.HasActiveFrame);

        // A paused or repeated same-time sample has a static boundary, so the
        // wipe must not keep the frame loop alive.
        timeline.Sample(Zero, 0);
        Assert.False(timeline.HasActiveFrame);
    }

    [StaFact]
    public void Pop_AllGeometryDisabled_InstallsNeutralPose()
    {
        var animation = CreateAnimation() with { Elastic = false, Rotate = false, FlyIn = false };
        var timeline = CreateTimeline(CreatePlan(1), animation);

        timeline.Pop(0, true, Zero);
        var glyph = timeline.Sample(Zero, 0).Glyphs[0];

        Assert.Equal(1, glyph.Scale, 9);
        Assert.Equal(0, glyph.OffsetX, 9);
        Assert.Equal(0, glyph.OffsetY, 9);
        Assert.True(glyph.Visible);
    }

    [StaFact]
    public void Pop_Duration_IsUnitWindowScaledBySpeedMultiplier()
    {
        var line = new LyricLine(
            TimeSpan.Zero,
            TimeSpan.FromSeconds(1),
            "字",
            null,
            [new LyricUnit("字", TimeSpan.Zero, false, TimeSpan.FromMilliseconds(500))]);
        // 500 ms * 0.8 = 400 ms; speed 2 halves it to 200 ms.
        var timeline = CreateTimeline(CreatePlan(1), CreateAnimation(speed: 2));
        timeline.SetLineProgress(line, TimeSpan.Zero);

        timeline.Pop(0, true, Zero);
        timeline.Sample(TimeSpan.FromMilliseconds(100), 0);
        Assert.True(timeline.HasActiveFrame);

        timeline.Sample(TimeSpan.FromMilliseconds(300), 0);
        Assert.False(timeline.HasActiveFrame);
    }

    private sealed class FakeEnergySource : IMusicEnergySource
    {
        public MusicEnergySnapshot Snapshot { get; set; }

        public MusicEnergySnapshot Read() => Snapshot;
    }

    private static LineAnimationTimeline CreateMusicTimeline(
        LineLayoutPlan plan,
        FakeEnergySource source,
        bool enabled = true,
        double intensity = 0.2,
        double maxLineScale = 1.3,
        bool syntheticPreview = false) =>
        new(
            plan,
            CreateAnimation(),
            motionAllowed: false,
            seed: 1234,
            source,
            new MusicReactiveOptions(enabled, intensity, syntheticPreview, maxLineScale));

    private static LineAnimationTimeline CreateTimeline(
        LineLayoutPlan plan,
        AnimationSettings? animation = null,
        bool motionAllowed = false,
        int seed = 1234,
        bool wordWipeEnabled = true) =>
        new(plan, animation ?? CreateAnimation(), motionAllowed, seed, wordWipeEnabled: wordWipeEnabled);

    private static LineLayoutPlan CreatePlan(
        int glyphCount,
        double textureScale = 1,
        double? translationOpacity = null)
    {
        var bitmap = new GlyphBitmap(new byte[4], 1, 1, 1, 1);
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
        MotionMode mode = MotionMode.WholeLine,
        GlitchBurstEffect[]? glitchBurst = null,
        GlitchPersistentEffect[]? glitchPersistent = null,
        double glitchIntensity = 0.5,
        double glitchIntervalSeconds = 7) => new(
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
        Mode: mode,
        Exit: ExitEffect.Fade,
        GlitchBurstEffects: glitchBurst ?? [],
        GlitchPersistentEffects: glitchPersistent ?? [],
        GlitchIntensity: glitchIntensity,
        GlitchIntervalSeconds: glitchIntervalSeconds);
}
