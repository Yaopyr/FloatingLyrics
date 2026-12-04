using System.Windows;
using System.Windows.Media.Media3D;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.Core.Config;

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
        int seed = 1234) =>
        new(plan, animation ?? CreateAnimation(), motionAllowed, seed);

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
