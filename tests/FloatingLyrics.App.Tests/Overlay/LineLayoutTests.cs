using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Materials;

namespace FloatingLyrics.App.Tests.Overlay;

/// <summary>
/// Locks down the layout numbers extracted from the former WPF visual
/// constructor. Glyph baking uses <see cref="RenderTargetBitmap"/>, so every
/// test runs on an STA thread.
/// </summary>
public class LineLayoutTests
{
    private const double Safety = 4;

    [StaFact]
    public void NoSpaceCjkUnits_AreSpacedByTheirTextAdvance()
    {
        var style = CreateStyle();
        var plan = BuildLinePlan(CreateLine("你好"), style, CreateAnimation());

        Assert.Equal(2, plan.Glyphs.Count);

        // The advance is the measured text width: the baked glow/outline padding
        // stays out of it so neighbouring glyphs may overlap.
        var advance = new TextMeasurer().Measure("你", CreateGlyphStyle(style)).Width;
        Assert.True(advance > 0);
        Assert.Equal(plan.Glyphs[0].Left + advance, plan.Glyphs[1].Left, 6);
        Assert.Equal(plan.Glyphs[0].Top, plan.Glyphs[1].Top, 6);
    }

    [StaFact]
    public void FlatLayoutWithoutMotion_HasNoPlaneMarginAndSingleTextureScale()
    {
        var plan = BuildLinePlan(
            CreateLine("你好"),
            CreateStyle(),
            CreateAnimation(perspective3D: false),
            motionAllowed: false);

        Assert.Equal(0, plan.PlaneMarginX);
        Assert.Equal(0, plan.PlaneMarginY);
        Assert.Equal(1, plan.TextureScale);
        AssertContentCornersInside(plan);
    }

    [StaFact]
    public void FlatLayoutWithMotion_KeepsThePlaneOriginAtTheSafetyOffset()
    {
        var plan = BuildLinePlan(
            CreateLine("你好"),
            CreateStyle(),
            CreateAnimation(perspective3D: false, floatAmplitude: 6, shakeAmplitude: 2),
            motionAllowed: true);

        // The 2D plane is placed as-is, so its origin lands on the safety
        // offset and the text core starts one margin further in.
        Assert.True(plan.PlaneMarginX > 0);
        Assert.True(plan.PlaneMarginY > 0);

        var origin = MapPlanePoint(plan.PlaneToWindow, new Point(0, 0));
        Assert.Equal(Safety, origin.X, 6);
        Assert.Equal(Safety, origin.Y, 6);

        var core = MapPlanePoint(plan.PlaneToWindow, new Point(plan.PlaneMarginX, plan.PlaneMarginY));
        Assert.Equal(Safety + plan.PlaneMarginX, core.X, 6);
        Assert.Equal(Safety + plan.PlaneMarginY, core.Y, 6);
        AssertContentCornersInside(plan);
    }

    [StaFact]
    public void PerspectiveLayout_UsesDoubleTextureAndSymmetricMargin()
    {
        var plan = BuildLinePlan(
            CreateLine("你好"),
            CreateStyle(),
            CreateAnimation(perspective3D: true),
            motionAllowed: false);

        Assert.Equal(2, plan.TextureScale);
        Assert.Equal(plan.LayoutWidth + 2 * plan.PlaneMarginX, plan.PlaneWidth, 6);
        Assert.Equal(plan.LayoutHeight + 2 * plan.PlaneMarginY, plan.PlaneHeight, 6);
    }

    [StaFact]
    public void PerspectiveLayout_ProjectsEveryContentCornerInsideContentSize()
    {
        // 24 characters also exercise the long-line projection used by the
        // max-width budget.
        var plan = BuildLinePlan(
            CreateLine(new string('你', 24)),
            CreateStyle(),
            CreateAnimation(perspective3D: true, floatAmplitude: 6, shakeAmplitude: 2),
            motionAllowed: true);

        Assert.Equal(24, plan.Glyphs.Count);
        AssertContentCornersInside(plan);
    }

    [StaFact]
    public void RandomPivot_KeepsProjectedContentInside()
    {
        // The strongest pose still has to fit: every line tilts around its own
        // seeded pivot, so the projected content has to stay inside the window.
        var animation = CreateAnimation(perspective3D: true) with
        {
            PerspectiveYawMax = 60,
            PerspectivePitchMax = 40,
            PerspectiveRollMax = 20,
        };

        foreach (var seed in new[] { 1, 2, 3, 4, 5 })
        {
            var style = CreateStyle() with { GlyphSizeSeed = seed };
            var plan = BuildLinePlan(CreateLine("你好世界"), style, animation, motionAllowed: true);
            AssertContentCornersInside(plan);
        }
    }

    [StaFact]
    public void RandomPivot_ReachesTheProjectionMatrix()
    {
        // Same line, same pose, same jitter (each Build gets a fresh Random(1234));
        // only the seeded pivot may differ, so a differing corner projection can
        // only come from the pivot handed to CreateMatrix.
        var animation = CreateAnimation(perspective3D: true);
        var first = BuildLinePlan(
            CreateLine("你好世界"), CreateStyle() with { GlyphSizeSeed = 1 }, animation);
        var second = BuildLinePlan(
            CreateLine("你好世界"), CreateStyle() with { GlyphSizeSeed = 2 }, animation);

        Assert.Equal(first.LayoutWidth, second.LayoutWidth, 6);
        Assert.Equal(first.PlaneMarginX, second.PlaneMarginX, 6);
        Assert.Equal(first.PlaneMarginY, second.PlaneMarginY, 6);

        var firstCorners = ProjectLayoutCorners(first);
        var secondCorners = ProjectLayoutCorners(second);

        Assert.True(
            firstCorners.Zip(secondCorners).Any(pair =>
                Math.Abs(pair.First.X - pair.Second.X) > 1e-6
                || Math.Abs(pair.First.Y - pair.Second.Y) > 1e-6),
            "Expected the seeded pivot to reach the projection matrix.");
    }

    [StaFact]
    public void PerspectiveParallaxOnly_UsesThe3DPipelineWithAFlatPose()
    {
        var plan = BuildLinePlan(
            CreateLine("你好"),
            CreateStyle(),
            CreateAnimation(perspectiveParallax: true, perspectiveStrength: 0.6),
            motionAllowed: false);

        // The 3D pipeline owns the 2x texture density and the plane margins.
        Assert.Equal(2, plan.TextureScale);
        Assert.True(plan.PlaneMarginX > 0);
        Assert.True(plan.PlaneMarginY > 0);
        Assert.Equal(plan.LayoutWidth + 2 * plan.PlaneMarginX, plan.PlaneWidth, 6);
        Assert.Equal(plan.LayoutHeight + 2 * plan.PlaneMarginY, plan.PlaneHeight, 6);

        // Without random perspective the base pose is flat: the layout rect
        // maps to an axis-aligned rectangle scaled by the 2x texture density.
        var left = plan.PlaneMarginX;
        var top = plan.PlaneMarginY;
        var topLeft = MapPlanePoint(plan.PlaneToWindow, new Point(left, top));
        var topRight = MapPlanePoint(plan.PlaneToWindow, new Point(left + plan.LayoutWidth, top));
        var bottomLeft = MapPlanePoint(plan.PlaneToWindow, new Point(left, top + plan.LayoutHeight));

        Assert.Equal(plan.LayoutWidth / plan.TextureScale, topRight.X - topLeft.X, 6);
        Assert.Equal(plan.LayoutHeight / plan.TextureScale, bottomLeft.Y - topLeft.Y, 6);
        Assert.Equal(topLeft.Y, topRight.Y, 6);
        Assert.Equal(topLeft.X, bottomLeft.X, 6);
        AssertContentCornersInside(plan);
    }

    [StaFact]
    public void PerspectiveParallaxOnly_KeepsTheStaticPositionCenteredAndSymmetricallyPadded()
    {
        var style = CreateStyle();
        var flat = BuildLinePlan(
            CreateLine("你好"),
            style,
            CreateAnimation(perspective3D: false),
            motionAllowed: false);
        var parallax = BuildLinePlan(
            CreateLine("你好"),
            style,
            CreateAnimation(perspectiveParallax: true, perspectiveStrength: 0.6),
            motionAllowed: false);

        var flatLayout = LayoutRectInWindow(flat);
        var parallaxLayout = LayoutRectInWindow(parallax);

        // Without mouse influence the projected layout is the flat rect. The
        // envelope only adds the same margin on both sides, so the resting text
        // keeps the flat line's centre on the window content.
        Assert.Equal(flat.ContentSize.Width / 2, (flatLayout.Left + flatLayout.Right) / 2, 6);
        Assert.Equal(flat.ContentSize.Height / 2, (flatLayout.Top + flatLayout.Bottom) / 2, 6);
        Assert.Equal(parallax.ContentSize.Width / 2, (parallaxLayout.Left + parallaxLayout.Right) / 2, 6);
        Assert.Equal(parallax.ContentSize.Height / 2, (parallaxLayout.Top + parallaxLayout.Bottom) / 2, 6);

        // The envelope slack is split symmetrically around the base layout.
        Assert.Equal(parallaxLayout.Left - Safety, parallax.ContentSize.Width - Safety - parallaxLayout.Right, 6);
        Assert.Equal(parallaxLayout.Top - Safety, parallax.ContentSize.Height - Safety - parallaxLayout.Bottom, 6);
        Assert.True(parallaxLayout.Left > Safety);
        Assert.True(parallaxLayout.Top > Safety);

        // The base layout keeps its flat size (the 2x texture is sampled back
        // down to DIPs, so only bitmap rounding differs); the envelope grew.
        Assert.InRange(Math.Abs(flatLayout.Width - parallaxLayout.Width), 0, 2.5);
        Assert.InRange(Math.Abs(flatLayout.Height - parallaxLayout.Height), 0, 2.5);
        Assert.True(parallax.ContentSize.Width > flat.ContentSize.Width);
        Assert.True(parallax.ContentSize.Height > flat.ContentSize.Height);
    }

    [StaFact]
    public void PerspectiveParallaxOnly_WithMotion_KeepsTheBaseLayoutCenteredInTheEnvelope()
    {
        var style = CreateStyle();
        var parallax = BuildLinePlan(
            CreateLine("你好世界"),
            style,
            CreateAnimation(perspectiveParallax: true, floatAmplitude: 6, shakeAmplitude: 2),
            motionAllowed: true);

        var parallaxLayout = LayoutRectInWindow(parallax);

        Assert.Equal(parallax.ContentSize.Width / 2, (parallaxLayout.Left + parallaxLayout.Right) / 2, 6);
        Assert.Equal(parallax.ContentSize.Height / 2, (parallaxLayout.Top + parallaxLayout.Bottom) / 2, 6);
        Assert.True(parallaxLayout.Left > Safety);
        Assert.True(parallaxLayout.Top > Safety);
        AssertContentCornersInside(parallax);
    }

    [StaFact]
    public void PerspectiveParallaxOnly_DoesNotConsumeTheJitterRandomStream()
    {
        var style = CreateStyle();
        var parallax = BuildLinePlan(
            CreateLine("你好世界"),
            style,
            CreateAnimation(perspectiveParallax: true, jitterPixels: 3, jitterDegrees: 5),
            motionAllowed: false);
        var flat = BuildLinePlan(
            CreateLine("你好世界"),
            style,
            CreateAnimation(jitterPixels: 3, jitterDegrees: 5),
            motionAllowed: false);

        // The flat pose must branch before any Resolve() call; otherwise the
        // per-glyph jitter would read a different part of the seeded stream.
        Assert.Equal(flat.Glyphs.Count, parallax.Glyphs.Count);
        for (var i = 0; i < flat.Glyphs.Count; i++)
        {
            Assert.Equal(flat.Glyphs[i].RestingRotation, parallax.Glyphs[i].RestingRotation, 12);
        }
    }

    [StaFact]
    public void PerspectiveParallaxAlongsidePerspective3D_KeepsTheRandomBasePoseAndOnlyAddsEnvelopeSlack()
    {
        var style = CreateStyle();
        var animation3D = CreateAnimation(perspective3D: true, jitterPixels: 2, jitterDegrees: 4);
        var only3D = BuildLinePlan(CreateLine("你好世界"), style, animation3D, motionAllowed: false);
        var both = BuildLinePlan(
            CreateLine("你好世界"),
            style,
            animation3D with { PerspectiveParallax = true },
            motionAllowed: false);

        // Enabling parallax adds no random draw and replaces nothing: same
        // texture scale, same glyphs, same random base pose.
        Assert.Equal(only3D.TextureScale, both.TextureScale);
        Assert.Equal(only3D.PlaneWidth, both.PlaneWidth, 6);
        Assert.Equal(only3D.LayoutWidth, both.LayoutWidth, 6);
        Assert.Equal(only3D.Glyphs.Count, both.Glyphs.Count);
        for (var i = 0; i < only3D.Glyphs.Count; i++)
        {
            Assert.Equal(only3D.Glyphs[i].Left, both.Glyphs[i].Left, 6);
            Assert.Equal(only3D.Glyphs[i].Top, both.Glyphs[i].Top, 6);
        }

        Assert.Equal(only3D.BasePose.YawDegrees, both.BasePose.YawDegrees, 9);
        Assert.Equal(only3D.BasePose.PitchDegrees, both.BasePose.PitchDegrees, 9);
        Assert.Equal(only3D.BasePose.RollDegrees, both.BasePose.RollDegrees, 9);
        Assert.Equal(only3D.BasePose.PerspectiveStrength, both.BasePose.PerspectiveStrength, 9);

        // The only layout difference is the worst-case mouse envelope.
        Assert.True(both.ContentSize.Width > only3D.ContentSize.Width);
        Assert.True(both.ContentSize.Height > only3D.ContentSize.Height);
        AssertContentCornersInside(both);

        // The random base pose still projects to its original size, now centred
        // in the enlarged content box so the resting line does not jump.
        var bothLayout = LayoutRectInWindow(both);
        Assert.Equal(both.ContentSize.Width / 2, (bothLayout.Left + bothLayout.Right) / 2, 6);
        Assert.Equal(both.ContentSize.Height / 2, (bothLayout.Top + bothLayout.Bottom) / 2, 6);
        Assert.Equal(only3D.ContentSize.Width - Safety * 2, bothLayout.Width, 6);
        Assert.Equal(only3D.ContentSize.Height - Safety * 2, bothLayout.Height, 6);
    }

    [StaFact]
    public void DualPerspective_KeepsTheRandomBasePosePivotAndProjectedPosition()
    {
        var style = CreateStyle() with { GlyphSizeSeed = 3 };
        var animation3D = CreateAnimation(
            perspective3D: true,
            floatAmplitude: 6,
            shakeAmplitude: 2,
            jitterPixels: 2,
            jitterDegrees: 4);
        var only3D = BuildLinePlan(CreateLine("你好世界"), style, animation3D, motionAllowed: true);
        var both = BuildLinePlan(
            CreateLine("你好世界"),
            style,
            animation3D with { PerspectiveParallax = true },
            motionAllowed: true);

        // Enabling mouse parallax next to random 3D changes no random draw: the
        // base pose, the seeded pivot, the glyphs and the plane are identical.
        Assert.Equal(only3D.BasePose, both.BasePose);
        Assert.True(Math.Abs(both.BasePose.YawDegrees) > 0);
        Assert.True(both.BasePose.PitchDegrees < 0);
        Assert.Equal(only3D.PivotX, both.PivotX, 9);
        Assert.Equal(only3D.PivotY, both.PivotY, 9);
        Assert.Equal(only3D.PlaneWidth, both.PlaneWidth, 6);
        Assert.Equal(only3D.PlaneHeight, both.PlaneHeight, 6);
        Assert.Equal(only3D.LayoutWidth, both.LayoutWidth, 6);
        Assert.Equal(only3D.LayoutHeight, both.LayoutHeight, 6);
        Assert.Equal(only3D.TextureScale, both.TextureScale);
        for (var i = 0; i < only3D.Glyphs.Count; i++)
        {
            Assert.Equal(only3D.Glyphs[i].Left, both.Glyphs[i].Left, 6);
            Assert.Equal(only3D.Glyphs[i].Top, both.Glyphs[i].Top, 6);
            Assert.Equal(only3D.Glyphs[i].RestingRotation, both.Glyphs[i].RestingRotation, 9);
        }

        // The extra envelope room is split symmetrically around the random base
        // projection: every base-projected point shifts by exactly half the
        // growth, so its position relative to the content centre is unchanged.
        var onlyLayout = LayoutRectInWindow(only3D);
        var bothLayout = LayoutRectInWindow(both);
        var shiftX = (both.ContentSize.Width - only3D.ContentSize.Width) / 2;
        var shiftY = (both.ContentSize.Height - only3D.ContentSize.Height) / 2;
        Assert.True(shiftX > 0);
        Assert.True(shiftY > 0);
        Assert.Equal(onlyLayout.Left + shiftX, bothLayout.Left, 6);
        Assert.Equal(onlyLayout.Right + shiftX, bothLayout.Right, 6);
        Assert.Equal(onlyLayout.Top + shiftY, bothLayout.Top, 6);
        Assert.Equal(onlyLayout.Bottom + shiftY, bothLayout.Bottom, 6);
        Assert.Equal(onlyLayout.Width, bothLayout.Width, 6);
        Assert.Equal(onlyLayout.Height, bothLayout.Height, 6);
        Assert.Equal(only3D.VisibleRectDip.X + shiftX, both.VisibleRectDip.X, 6);
        Assert.Equal(only3D.VisibleRectDip.Y + shiftY, both.VisibleRectDip.Y, 6);
        Assert.Equal(only3D.VisibleRectDip.Width, both.VisibleRectDip.Width, 6);
        Assert.Equal(only3D.VisibleRectDip.Height, both.VisibleRectDip.Height, 6);
        Assert.Equal(
            onlyLayout.Left - only3D.ContentSize.Width / 2,
            bothLayout.Left - both.ContentSize.Width / 2,
            6);
        Assert.Equal(
            onlyLayout.Top - only3D.ContentSize.Height / 2,
            bothLayout.Top - both.ContentSize.Height / 2,
            6);

        // The per-frame matrix at the random base pose is the layout matrix.
        AssertMatricesEqual(
            both.PlaneToWindow,
            PerspectiveProjection.BuildPlaneToWindow(both, both.BasePose),
            9);
        AssertContentCornersInside(both);
    }

    [StaFact]
    public void DualPerspective_EnvelopeCoversEveryAllowedPoseAtTheExtremeBase()
    {
        // Maximum sliders and strength 1; the fixed random stream yields the
        // random base pose right at the slider limits, so the full 30% mouse
        // increment reaches the 78/52 degree corner.
        var animation = CreateAnimation(
            perspective3D: true,
            floatAmplitude: 6,
            shakeAmplitude: 2,
            perspectiveParallax: true,
            perspectiveStrength: 1) with
        {
            PerspectiveYawMax = 60,
            PerspectivePitchMax = 40,
            PerspectiveRollMax = 20,
        };

        foreach (var (draws, expectedYaw) in new[]
                 {
                     (Draws: new[] { 1.0, 1.0, 1.0 }, ExpectedYaw: 60.0),
                     (Draws: new[] { 1.0, 0.0, 1.0 }, ExpectedYaw: -60.0),
                 })
        {
            var style = CreateStyle();
            var plan = BuildLinePlan(
                CreateLine("你好世界"),
                style,
                animation,
                motionAllowed: true,
                random: new SequenceRandom(draws));
            var only3D = BuildLinePlan(
                CreateLine("你好世界"),
                style,
                animation with { PerspectiveParallax = false },
                motionAllowed: true,
                random: new SequenceRandom(draws));

            Assert.Equal(expectedYaw, plan.BasePose.YawDegrees, 9);
            Assert.Equal(-40, plan.BasePose.PitchDegrees, 9);
            Assert.Equal(20, plan.BasePose.RollDegrees, 9);
            Assert.Equal(1, plan.BasePose.PerspectiveStrength, 9);
            Assert.Equal(only3D.BasePose, plan.BasePose);
            Assert.True(plan.PerspectiveEnabled);

            // The dual envelope is strictly larger than the random-only layout.
            Assert.True(plan.ContentSize.Width > only3D.ContentSize.Width);
            Assert.True(plan.ContentSize.Height > only3D.ContentSize.Height);
            AssertContentCornersInside(plan);
            AssertMatricesEqual(
                plan.PlaneToWindow,
                PerspectiveProjection.BuildPlaneToWindow(plan, plan.BasePose),
                9);

            var direction = Math.Sign(expectedYaw);
            var extreme = PerspectiveLayout.Compose(plan.BasePose, 60, 40, direction, 1, 1);
            Assert.Equal(78 * direction, extreme.YawDegrees, 9);
            Assert.Equal(-52, extreme.PitchDegrees, 9);
            Assert.Equal(20, extreme.RollDegrees, 9);
            Assert.Equal(1, extreme.PerspectiveStrength, 9);
            AssertProjectedContentInside(plan, extreme);

            // Sample the whole reachable cursor square on a grid that does not
            // line up with the envelope's own samples, immune to clipping and
            // to any corner falling behind the eye.
            const int steps = 24;
            for (var i = 0; i <= steps; i++)
            {
                var horizontal = -1 + 2.0 * i / steps;
                for (var j = 0; j <= steps; j++)
                {
                    var vertical = -1 + 2.0 * j / steps;
                    var pose = PerspectiveLayout.Compose(plan.BasePose, 60, 40, horizontal, vertical, 1);
                    Assert.InRange(pose.YawDegrees, -78 - 1e-9, 78 + 1e-9);
                    Assert.InRange(pose.PitchDegrees, -52 - 1e-9, 52 + 1e-9);
                    Assert.Equal(plan.BasePose.RollDegrees, pose.RollDegrees, 9);
                    Assert.Equal(plan.BasePose.PerspectiveStrength, pose.PerspectiveStrength, 9);
                    AssertProjectedContentInside(plan, pose);
                }
            }
        }
    }

    [StaFact]
    public void DualPerspective_WithMaxSlidersAndRandomSeeds_EnvelopeCoversAllowedPoses()
    {
        var animation = CreateAnimation(
            perspective3D: true,
            floatAmplitude: 6,
            shakeAmplitude: 2,
            perspectiveParallax: true,
            perspectiveStrength: 1) with
        {
            PerspectiveYawMax = 60,
            PerspectivePitchMax = 40,
            PerspectiveRollMax = 20,
        };

        foreach (var seed in new[] { 1, 2, 3, 4, 5 })
        {
            var style = CreateStyle() with { GlyphSizeSeed = seed };
            var plan = BuildLinePlan(CreateLine("你好世界"), style, animation, motionAllowed: true);

            Assert.True(plan.PerspectiveEnabled);
            Assert.True(Math.Abs(plan.BasePose.YawDegrees) > 0);
            Assert.True(plan.BasePose.PitchDegrees < 0);
            Assert.InRange(plan.BasePose.RollDegrees, -20, 20);
            Assert.InRange(plan.BasePose.PerspectiveStrength, 0.35 - 1e-9, 1 + 1e-9);
            AssertContentCornersInside(plan);
            AssertMatricesEqual(
                plan.PlaneToWindow,
                PerspectiveProjection.BuildPlaneToWindow(plan, plan.BasePose),
                9);

            const int steps = 8;
            for (var i = 0; i <= steps; i++)
            {
                var horizontal = -1 + 2.0 * i / steps;
                for (var j = 0; j <= steps; j++)
                {
                    var vertical = -1 + 2.0 * j / steps;
                    var pose = PerspectiveLayout.Compose(plan.BasePose, 60, 40, horizontal, vertical, 1);
                    Assert.InRange(pose.YawDegrees, -78 - 1e-9, 78 + 1e-9);
                    Assert.InRange(pose.PitchDegrees, -52 - 1e-9, 52 + 1e-9);
                    Assert.Equal(plan.BasePose.RollDegrees, pose.RollDegrees, 9);
                    Assert.Equal(plan.BasePose.PerspectiveStrength, pose.PerspectiveStrength, 9);
                    AssertProjectedContentInside(plan, pose);
                }
            }
        }
    }

    [StaFact]
    public void FourSwitchCombinations_LockTheBasePoseAndEnvelopeSemantics()
    {
        var style = CreateStyle();
        var line = CreateLine("你好世界");

        var offOff = BuildLinePlan(
            line,
            style,
            CreateAnimation(perspective3D: false, perspectiveParallax: false, perspectiveStrength: 0.75));
        var randomOnly = BuildLinePlan(
            line,
            style,
            CreateAnimation(perspective3D: true, perspectiveParallax: false, perspectiveStrength: 0.75));
        var parallaxOnly = BuildLinePlan(
            line,
            style,
            CreateAnimation(perspective3D: false, perspectiveParallax: true, perspectiveStrength: 0.75));
        var both = BuildLinePlan(
            line,
            style,
            CreateAnimation(perspective3D: true, perspectiveParallax: true, perspectiveStrength: 0.75));

        // Both off: the legacy flat 1x path, no 3D projection metadata.
        Assert.False(offOff.PerspectiveEnabled);
        Assert.Equal(1, offOff.TextureScale);
        Assert.Equal(default(PerspectivePose), offOff.BasePose);
        Assert.Equal(default(Rect), offOff.VisibleRectDip);
        AssertMatricesEqual(offOff.PlaneToWindow, PerspectiveProjection.BuildPlaneToWindow(offOff, default), 9);
        AssertContentCornersInside(offOff);

        // Random 3D only: random base pose with its rolled tilt and strength t,
        // projected once, without any mouse envelope.
        Assert.True(randomOnly.PerspectiveEnabled);
        Assert.Equal(2, randomOnly.TextureScale);
        Assert.True(Math.Abs(randomOnly.BasePose.YawDegrees) > 0);
        Assert.True(randomOnly.BasePose.PitchDegrees < 0);
        Assert.InRange(randomOnly.BasePose.PerspectiveStrength, 0.75 * 0.35 - 1e-9, 0.75 + 1e-9);
        AssertMatricesEqual(
            randomOnly.PlaneToWindow,
            PerspectiveProjection.BuildPlaneToWindow(randomOnly, randomOnly.BasePose),
            9);
        AssertContentCornersInside(randomOnly);

        // Parallax only: flat zero-angle base that keeps the configured
        // strength; the mouse stays within 30% of the slider limit per axis.
        Assert.True(parallaxOnly.PerspectiveEnabled);
        Assert.Equal(2, parallaxOnly.TextureScale);
        Assert.Equal(0, parallaxOnly.BasePose.YawDegrees, 9);
        Assert.Equal(0, parallaxOnly.BasePose.PitchDegrees, 9);
        Assert.Equal(0, parallaxOnly.BasePose.RollDegrees, 9);
        Assert.Equal(0.75, parallaxOnly.BasePose.PerspectiveStrength, 9);
        AssertContentCornersInside(parallaxOnly);
        foreach (var (horizontal, vertical) in new[] { (-1.0, -1.0), (1.0, 1.0), (-1.0, 1.0), (1.0, -1.0) })
        {
            var pose = PerspectiveLayout.Compose(parallaxOnly.BasePose, 20, 8, horizontal, vertical, 1);
            Assert.InRange(pose.YawDegrees, -10 - 1e-9, 10 + 1e-9);
            Assert.InRange(pose.PitchDegrees, -4 - 1e-9, 4 + 1e-9);
            Assert.Equal(0, pose.RollDegrees, 9);
            Assert.Equal(0.75, pose.PerspectiveStrength, 9);
            AssertProjectedContentInside(parallaxOnly, pose);
        }

        // Both on: the random base pose is identical to random-only (same
        // random stream), the envelope grows, and every composed pose stays
        // inside the content box with roll and strength untouched.
        Assert.Equal(randomOnly.BasePose, both.BasePose);
        Assert.True(both.ContentSize.Width > randomOnly.ContentSize.Width);
        Assert.True(both.ContentSize.Height > randomOnly.ContentSize.Height);
        AssertContentCornersInside(both);
        for (var i = -1; i <= 1; i++)
        {
            for (var j = -1; j <= 1; j++)
            {
                var pose = PerspectiveLayout.Compose(both.BasePose, 20, 8, i, j, 1);
                Assert.Equal(both.BasePose.RollDegrees, pose.RollDegrees, 9);
                Assert.Equal(both.BasePose.PerspectiveStrength, pose.PerspectiveStrength, 9);
                AssertProjectedContentInside(both, pose);
            }
        }
    }

    [StaFact]
    public void PerspectiveParallaxOnly_EnvelopeCoversEveryAllowedPose()
    {
        var animation = CreateAnimation(
            floatAmplitude: 6,
            shakeAmplitude: 2,
            perspectiveParallax: true,
            perspectiveStrength: 1) with
        {
            PerspectiveYawMax = 60,
            PerspectivePitchMax = 40,
        };
        var plan = BuildLinePlan(CreateLine("你好世界"), CreateStyle(), animation, motionAllowed: true);

        Assert.True(plan.PerspectiveEnabled);
        Assert.Equal(0, plan.BasePose.YawDegrees, 9);
        Assert.Equal(0, plan.BasePose.PitchDegrees, 9);

        // Sample the reachable normalised cursor square on a grid that does not
        // line up with the envelope's own samples, including every extreme.
        const int steps = 24;
        for (var i = 0; i <= steps; i++)
        {
            var horizontal = -1 + 2.0 * i / steps;
            for (var j = 0; j <= steps; j++)
            {
                var vertical = -1 + 2.0 * j / steps;
                var pose = PerspectiveLayout.Compose(plan.BasePose, 60, 40, horizontal, vertical, 1);
                AssertProjectedContentInside(plan, pose);
            }
        }
    }

    [StaFact]
    public void PerspectiveParallaxOnly_KeepsTheBaseProjectionCenteredAndDerivesThePerFrameMatrix()
    {
        var animation = CreateAnimation(
            floatAmplitude: 6,
            shakeAmplitude: 2,
            perspectiveParallax: true,
            perspectiveStrength: 0.6) with
        {
            PerspectiveYawMax = 30,
            PerspectivePitchMax = 20,
        };
        var plan = BuildLinePlan(CreateLine("你好世界"), CreateStyle(), animation, motionAllowed: true);

        Assert.True(plan.PerspectiveEnabled);

        // The per-frame matrix rebuilt from the stored metadata at the base pose
        // is the layout matrix: nothing moves until the mouse does.
        var rebuilt = PerspectiveProjection.BuildPlaneToWindow(plan, plan.BasePose);
        AssertMatricesEqual(plan.PlaneToWindow, rebuilt, 9);

        // The visible lyric rect is the base-projected layout rect in content
        // DIPs, centred on the content box.
        Assert.Equal(plan.LayoutWidth / plan.TextureScale, plan.VisibleRectDip.Width, 6);
        Assert.Equal(plan.LayoutHeight / plan.TextureScale, plan.VisibleRectDip.Height, 6);
        Assert.Equal(plan.ContentSize.Width / 2, plan.VisibleRectDip.X + plan.VisibleRectDip.Width / 2, 6);
        Assert.Equal(plan.ContentSize.Height / 2, plan.VisibleRectDip.Y + plan.VisibleRectDip.Height / 2, 6);

        // The base projection is centred with the envelope slack split evenly.
        var layout = LayoutRectInWindow(plan);
        Assert.Equal(plan.ContentSize.Width / 2, (layout.Left + layout.Right) / 2, 6);
        Assert.Equal(plan.ContentSize.Height / 2, (layout.Top + layout.Bottom) / 2, 6);
        Assert.Equal(layout.Left - Safety, plan.ContentSize.Width - Safety - layout.Right, 6);
        Assert.Equal(layout.Top - Safety, plan.ContentSize.Height - Safety - layout.Bottom, 6);
        Assert.True(layout.Left > Safety);
        Assert.True(layout.Top > Safety);
    }

    [StaFact]
    public void Perspective3DOnly_RebuildsTheLayoutMatrixFromTheBasePose()
    {
        var plan = BuildLinePlan(
            CreateLine("你好世界"),
            CreateStyle(),
            CreateAnimation(perspective3D: true, floatAmplitude: 6, shakeAmplitude: 2),
            motionAllowed: true);

        Assert.True(plan.PerspectiveEnabled);
        var rebuilt = PerspectiveProjection.BuildPlaneToWindow(plan, plan.BasePose);
        AssertMatricesEqual(plan.PlaneToWindow, rebuilt, 9);
    }

    [StaFact]
    public void FlatLayout_HasNoPerFrameProjectionOverride()
    {
        var plan = BuildLinePlan(
            CreateLine("你好"),
            CreateStyle(),
            CreateAnimation(perspective3D: false, perspectiveParallax: false),
            motionAllowed: false);

        Assert.False(plan.PerspectiveEnabled);
        var rebuilt = PerspectiveProjection.BuildPlaneToWindow(plan, plan.BasePose);
        AssertMatricesEqual(plan.PlaneToWindow, rebuilt, 9);
    }

    [StaFact]
    public void BothPerspectiveSwitchesOff_KeepTheFlatLayout()
    {
        var plan = BuildLinePlan(
            CreateLine("你好"),
            CreateStyle(),
            CreateAnimation(perspective3D: false, perspectiveParallax: false),
            motionAllowed: false);

        Assert.Equal(1, plan.TextureScale);
        Assert.Equal(0, plan.PlaneMarginX);
        Assert.Equal(0, plan.PlaneMarginY);
        var origin = MapPlanePoint(plan.PlaneToWindow, new Point(0, 0));
        Assert.Equal(Safety, origin.X, 6);
        Assert.Equal(Safety, origin.Y, 6);
        Assert.Equal(plan.PlaneWidth + Safety * 2, plan.ContentSize.Width, 6);
        Assert.Equal(plan.PlaneHeight + Safety * 2, plan.ContentSize.Height, 6);
        AssertContentCornersInside(plan);
    }

    [StaFact]
    public void PerspectiveParallaxOnly_ProjectsContentInsideContentSizeAtMaximumStrength()
    {
        var animation = CreateAnimation(
            floatAmplitude: 6,
            shakeAmplitude: 2,
            perspectiveParallax: true,
            perspectiveStrength: 1) with
        {
            PerspectiveYawMax = 60,
            PerspectivePitchMax = 40,
            PerspectiveRollMax = 20,
        };

        foreach (var seed in new[] { 1, 2, 3, 4, 5 })
        {
            var style = CreateStyle() with { GlyphSizeSeed = seed };
            var plan = BuildLinePlan(CreateLine("你好世界"), style, animation, motionAllowed: true);
            AssertContentCornersInside(plan);
        }
    }

    [StaFact]
    public void MouseEnvelope_HoldsUnderADenseCursorGridOnWrappedLongLinesAtMaxSliders()
    {
        // Max sliders and strength 1: the mouse can drive a random base already
        // at the 60/40 slider limits all the way to the 78/52 degree 30%
        // increment corner. Wrapping a 20-glyph line into two rows makes the layout long
        // and off-square, and the extreme base (+60, -40, roll +20) puts the
        // eye-clearance switch curve inside the reachable angle box. The dense
        // cursor grid below is deliberately much finer than - and independent
        // of - the envelope's own sampling.
        var animation = CreateAnimation(
            perspective3D: true,
            floatAmplitude: 6,
            shakeAmplitude: 2,
            perspectiveParallax: true,
            perspectiveStrength: 1) with
        {
            PerspectiveYawMax = 60,
            PerspectivePitchMax = 40,
            PerspectiveRollMax = 20,
        };
        var draws = new[] { 1.0, 1.0, 1.0 };

        foreach (var seed in new[] { 1, 2, 3 })
        {
            var plan = BuildLinePlan(
                CreateLine(new string('歌', 20)),
                CreateStyle() with { GlyphSizeSeed = seed },
                animation,
                motionAllowed: true,
                maxContentWidthDip: 400,
                maxRows: 2,
                random: new SequenceRandom(draws));

            Assert.Equal(60, plan.BasePose.YawDegrees, 9);
            Assert.Equal(-40, plan.BasePose.PitchDegrees, 9);
            Assert.Equal(20, plan.BasePose.RollDegrees, 9);
            Assert.True(plan.LayoutWidth > plan.LayoutHeight);

            AssertEveryCursorSampleInsideContent(plan, 60, 40, steps: 161);
        }
    }

    [StaFact]
    public void MouseEnvelope_ScalesWithConfiguredParallaxAmount()
    {
        var animation = CreateAnimation(
            perspective3D: true,
            perspectiveParallax: true,
            perspectiveStrength: 1) with
        {
            PerspectiveYawMax = 60,
            PerspectivePitchMax = 40,
            PerspectiveRollMax = 20,
        };
        var draws = new[] { 1.0, 1.0, 1.0 };
        var line = CreateLine("你好世界");
        var low = BuildLinePlan(
            line,
            CreateStyle(),
            animation with { PerspectiveParallaxAmount = 0.1 },
            motionAllowed: true,
            random: new SequenceRandom(draws));
        var high = BuildLinePlan(
            line,
            CreateStyle(),
            animation with { PerspectiveParallaxAmount = 1.0 },
            motionAllowed: true,
            random: new SequenceRandom(draws));

        Assert.Equal(low.BasePose, high.BasePose);
        Assert.True(high.ContentSize.Width > low.ContentSize.Width);
        Assert.True(high.ContentSize.Height > low.ContentSize.Height);

        var extreme = PerspectiveLayout.Compose(high.BasePose, 60, 40, 1, 1, 1, 1.0);
        Assert.Equal(120, extreme.YawDegrees, 9);
        Assert.Equal(-80, extreme.PitchDegrees, 9);
        AssertProjectedContentInside(high, extreme);
        AssertEveryCursorSampleInsideContent(high, 60, 40, steps: 101, mouseDeltaRatio: 1.0);
    }

    [StaFact]
    public void MouseEnvelope_HoldsUnderADenseCursorGridForFlatLongLinesAtMaxSliders()
    {
        var animation = CreateAnimation(
            floatAmplitude: 6,
            shakeAmplitude: 2,
            perspectiveParallax: true,
            perspectiveStrength: 1) with
        {
            PerspectiveYawMax = 60,
            PerspectivePitchMax = 40,
        };
        var line = CreateLine(new string('歌', 24));

        // A single very wide row ...
        var wide = BuildLinePlan(line, CreateStyle(), animation, motionAllowed: true);
        Assert.True(wide.LayoutWidth > 1000);
        AssertEveryCursorSampleInsideContent(wide, 60, 40, steps: 101);

        // ... and the same line wrapped to two rows, where the layout height
        // is no longer negligible against its width.
        var wrapped = BuildLinePlan(
            line,
            CreateStyle(),
            animation,
            motionAllowed: true,
            maxContentWidthDip: 400,
            maxRows: 2);
        Assert.True(wrapped.LayoutWidth > wrapped.LayoutHeight);
        AssertEveryCursorSampleInsideContent(wrapped, 60, 40, steps: 161);
    }

    [StaFact]
    public void TranslationWiderThanTheLine_WidensContentSize()
    {
        const string translation = "a much wider translation than the two glyph line";
        var style = CreateStyle();
        var animation = CreateAnimation();
        var plain = BuildLinePlan(CreateLine("你好"), style, animation);
        var plan = BuildLinePlan(
            CreateLine("你好", translation),
            style,
            animation,
            new TranslationStyle(1, 0.8),
            motionAllowed: false);

        Assert.NotNull(plan.Translation);
        Assert.True(plan.Translation!.Width > plain.LayoutWidth);
        Assert.True(plan.LayoutWidth > plain.LayoutWidth);
        Assert.True(plan.LayoutWidth >= plan.Translation.Width);
        Assert.True(plan.ContentSize.Width >= plan.Translation.Width);
        Assert.Equal(0.8, plan.TranslationOpacity, 6);
        Assert.True(plan.TranslationLeft >= plan.PlaneMarginX);
        AssertContentCornersInside(plan);
    }

    [StaFact]
    public void GlassLayout_UsesShellAndMaskLayers_WithIdenticalGeometryToStandard()
    {
        var animation = CreateAnimation(
            perspective3D: true,
            floatAmplitude: 4,
            shakeAmplitude: 1,
            jitterPixels: 3,
            jitterDegrees: 5);
        var translation = new TranslationStyle(0.55, 0.85);
        var standardStyle = CreateStyle() with { OutlineThickness = 2, GlowStrength = 0.6 };
        var glassStyle = standardStyle with
        {
            Material = GlyphMaterial.Acrylic,
            MaterialStrength = 0.6,
            RenderMode = GlyphRenderMode.Glass,
            Recipe = GlyphMaterialPolicy.BuildRecipe(GlyphMaterial.Acrylic, 0.6),
        };

        var cache = new GlyphBitmapCache();
        LineLayoutPlan Build(LineStyle style) => LineLayoutBuilder.Build(
            CreateLine("你好", "翻译"),
            style,
            cache,
            animation,
            translation,
            new TextMeasurer(),
            new Random(1234),
            motionAllowed: true);

        var standard = Build(standardStyle);
        var glass = Build(glassStyle);

        // Same geometry: the glass layers must land exactly where the normal
        // composite lands.
        Assert.Equal(standard.Glyphs.Count, glass.Glyphs.Count);
        Assert.Equal(2, glass.Glyphs.Count);
        Assert.Equal(standard.LayoutWidth, glass.LayoutWidth, 9);
        Assert.Equal(standard.LayoutHeight, glass.LayoutHeight, 9);
        Assert.Equal(standard.PlaneWidth, glass.PlaneWidth, 9);
        Assert.Equal(standard.PlaneHeight, glass.PlaneHeight, 9);
        Assert.Equal(standard.PlaneMarginX, glass.PlaneMarginX, 9);
        Assert.Equal(standard.PlaneMarginY, glass.PlaneMarginY, 9);
        Assert.Equal(standard.TextureScale, glass.TextureScale, 9);
        Assert.Equal(standard.ContentSize.Width, glass.ContentSize.Width, 9);
        Assert.Equal(standard.ContentSize.Height, glass.ContentSize.Height, 9);
        Assert.Equal(standard.TranslationLeft, glass.TranslationLeft, 9);
        Assert.Equal(standard.TranslationTop, glass.TranslationTop, 9);
        for (var i = 0; i < standard.Glyphs.Count; i++)
        {
            var expected = standard.Glyphs[i];
            var actual = glass.Glyphs[i];
            Assert.Equal(expected.Left, actual.Left, 9);
            Assert.Equal(expected.Top, actual.Top, 9);
            Assert.Equal(expected.RestingRotation, actual.RestingRotation, 9);
            Assert.Equal(expected.Bitmap.PixelWidth, actual.Bitmap.PixelWidth);
            Assert.Equal(expected.Bitmap.PixelHeight, actual.Bitmap.PixelHeight);
            Assert.Equal(expected.Bitmap.Width, actual.Bitmap.Width, 9);
            Assert.Equal(expected.Bitmap.Height, actual.Bitmap.Height, 9);
        }

        // Standard plans carry no glass layers; glass plans carry a mask for
        // every glyph and for the translation, sized exactly like the overlay.
        Assert.False(standard.HasGlassLayers);
        Assert.All(standard.Glyphs, glyph => Assert.Null(glyph.Mask));
        Assert.Null(standard.TranslationMask);
        Assert.True(glass.HasGlassLayers);
        Assert.NotNull(glass.Translation);
        Assert.NotNull(glass.TranslationMask);
        Assert.Equal(glass.Translation!.PixelWidth, glass.TranslationMask!.PixelWidth);
        Assert.Equal(glass.Translation.PixelHeight, glass.TranslationMask.PixelHeight);
        foreach (var glyph in glass.Glyphs)
        {
            Assert.NotNull(glyph.Mask);
            Assert.Equal(glyph.Bitmap.PixelWidth, glyph.Mask!.PixelWidth);
            Assert.Equal(glyph.Bitmap.PixelHeight, glyph.Mask.PixelHeight);
        }

        // The overlay bitmap is the shell layer, not the opaque composite.
        Assert.NotEqual(standard.Glyphs[0].Bitmap.Pixels, glass.Glyphs[0].Bitmap.Pixels);
        Assert.NotEqual(standard.Glyphs[0].Bitmap.Pixels, glass.Glyphs[0].Mask!.Pixels);
        Assert.NotEqual(standard.Translation!.Pixels, glass.Translation.Pixels);
        Assert.NotEqual(standard.Translation.Pixels, glass.TranslationMask.Pixels);
    }

    [StaFact]
    public void GlowStrength_DoesNotChangeGlyphAdvanceWidths()
    {
        var off = BuildLinePlan(CreateLine("你好世界"), CreateStyle(), CreateAnimation());
        var on = BuildLinePlan(
            CreateLine("你好世界"),
            CreateStyle() with { GlowStrength = 1 },
            CreateAnimation());

        Assert.Equal(off.Glyphs.Count, on.Glyphs.Count);
        for (var i = 0; i < off.Glyphs.Count; i++)
        {
            // Advance widths live outside the baked bitmap padding, so turning
            // the glow on must not shift glyph positions.
            Assert.Equal(off.Glyphs[i].Left, on.Glyphs[i].Left, 6);
            Assert.Equal(off.Glyphs[i].Top, on.Glyphs[i].Top, 6);
        }

        // The glow only grows the baked bitmap padding; the advance is untouched.
        Assert.True(on.Glyphs[0].Bitmap.PixelWidth > off.Glyphs[0].Bitmap.PixelWidth);
        Assert.True(on.Glyphs[0].Bitmap.PixelHeight > off.Glyphs[0].Bitmap.PixelHeight);
    }

    [StaFact]
    public void PerUnitSizes_AreDeterministicAndVary()
    {
        var style = CreateStyle() with { GlyphSizeVariation = 0.3, GlyphSizeSeed = 1234 };
        var animation = CreateAnimation();

        var first = BuildLinePlan(CreateLine("一二三四五六七八"), style, animation)
            .Glyphs.Select(glyph => glyph.Bitmap.PixelHeight)
            .ToArray();
        var second = BuildLinePlan(CreateLine("一二三四五六七八"), style, animation)
            .Glyphs.Select(glyph => glyph.Bitmap.PixelHeight)
            .ToArray();

        Assert.Equal(first, second);
        Assert.True(
            first.Distinct().Count() >= 2,
            $"Expected at least two distinct heights, got [{string.Join(", ", first)}].");
    }

    [StaFact]
    public void PerUnitSizes_AreVerticallyCentered()
    {
        var style = CreateStyle() with { GlyphSizeVariation = 0.3, GlyphSizeSeed = 1234 };
        var plan = BuildLinePlan(CreateLine("一二三四五六七八"), style, CreateAnimation());

        var center = plan.Glyphs[0].Top + plan.Glyphs[0].Bitmap.Height / 2;
        foreach (var glyph in plan.Glyphs)
        {
            Assert.Equal(center, glyph.Top + glyph.Bitmap.Height / 2, 0.01);
        }
    }

    [StaFact]
    public void PerUnitSizes_KeepLongLineInsideContent()
    {
        var style = CreateStyle() with { GlyphSizeVariation = 0.3, GlyphSizeSeed = 1234 };
        var plan = BuildLinePlan(
            CreateLine(new string('你', 24)),
            style,
            CreateAnimation(perspective3D: true, floatAmplitude: 6, shakeAmplitude: 2),
            motionAllowed: true);

        Assert.Equal(24, plan.Glyphs.Count);
        AssertContentCornersInside(plan);
    }

    [StaFact]
    public void WholeLineMode_DoesNotVaryGlyphHeights()
    {
        var plan = BuildLinePlan(CreateLine("你好世界你好"), CreateStyle(), CreateAnimation());

        var heights = plan.Glyphs.Select(glyph => glyph.Bitmap.PixelHeight).Distinct().ToArray();
        Assert.Single(heights);
    }

    [StaFact]
    public void WholeLineMode_MixedHeightsKeepTopAlignment()
    {
        // Mixed CJK/Latin text has different bitmap heights, but with no
        // per-character variation the glyphs must keep the old top alignment
        // (no vertical centering offset).
        var plan = BuildLinePlan(CreateLine("你好 Ab"), CreateStyle(), CreateAnimation());

        var top = plan.Glyphs[0].Top;
        foreach (var glyph in plan.Glyphs)
        {
            Assert.Equal(top, glyph.Top, 6);
        }
    }

    [StaFact]
    public void ProjectedGlyphCorners_StayInsideContentSize()
    {
        // Independent of AssertContentCornersInside: project every actual glyph
        // rect (bitmap corners), not just the layout rect.
        var animation = CreateAnimation(perspective3D: true, floatAmplitude: 6, shakeAmplitude: 2);

        foreach (var seed in new[] { 1, 2, 3, 4, 5 })
        {
            var style = CreateStyle() with { GlyphSizeVariation = 0.3, GlyphSizeSeed = seed };
            var plan = BuildLinePlan(CreateLine("你好世界"), style, animation, motionAllowed: true);

            foreach (var glyph in plan.Glyphs)
            {
                var right = glyph.Left + glyph.Bitmap.Width;
                var bottom = glyph.Top + glyph.Bitmap.Height;
                Point[] corners =
                [
                    new(glyph.Left, glyph.Top),
                    new(right, glyph.Top),
                    new(right, bottom),
                    new(glyph.Left, bottom),
                ];

                foreach (var corner in corners)
                {
                    var projected = plan.PlaneToWindow.Transform(new Point4D(corner.X, corner.Y, 0, 1));
                    Assert.True(
                        projected.W > 0,
                        $"Seed {seed}: glyph corner ({corner.X}, {corner.Y}) fell behind the eye.");

                    var x = projected.X / projected.W;
                    var y = projected.Y / projected.W;
                    Assert.InRange(x, -1e-3, plan.ContentSize.Width + 1e-3);
                    Assert.InRange(y, -1e-3, plan.ContentSize.Height + 1e-3);
                }
            }
        }
    }

    [StaFact]
    public void SeedDrivenSizePattern_SurvivesFontSizeRebuild()
    {
        // Prepare() can rebuild a line at a smaller base font for width fit; the
        // seeded size pattern must keep the same relative ordering of glyph
        // heights so a relay-out does not reshuffle the per-character sizes.
        const string text = "一二三四五六七八";
        var style = CreateStyle() with { GlyphSizeVariation = 0.3, GlyphSizeSeed = 2024 };
        var animation = CreateAnimation();

        var large = BuildLinePlan(CreateLine(text), style, animation)
            .Glyphs.Select(glyph => glyph.Bitmap.PixelHeight)
            .ToArray();
        var small = BuildLinePlan(CreateLine(text), style with { FontSize = 22 }, animation)
            .Glyphs.Select(glyph => glyph.Bitmap.PixelHeight)
            .ToArray();

        // Pixel rounding can swap near-ties, but the extremes of the seeded
        // pattern must stay on the same glyphs.
        Assert.Equal(Array.IndexOf(large, large.Max()), Array.IndexOf(small, small.Max()));
        Assert.Equal(Array.IndexOf(large, large.Min()), Array.IndexOf(small, small.Min()));
        Assert.Equal(large.Length, small.Length);
    }

    [Fact]
    public void LongLine_WrapsAtTheConfiguredWidthInsteadOfShrinking()
    {
        var text = new string('歌', 20);
        var line = CreateLine(text);
        var style = CreateStyle();
        var animation = CreateAnimation(perspective3D: false);

        var single = BuildLinePlan(line, style, animation);
        var wrapped = BuildLinePlan(line, style, animation, maxContentWidthDip: 200);

        // The wrapped line keeps the base glyph sizes and grows vertically.
        Assert.Equal(
            single.Glyphs.Max(glyph => glyph.Bitmap.PixelHeight),
            wrapped.Glyphs.Max(glyph => glyph.Bitmap.PixelHeight));
        Assert.True(wrapped.LayoutHeight > single.LayoutHeight);
        Assert.True(wrapped.Glyphs.Select(glyph => glyph.Top).Distinct().Count() > 1);

        // The visible content stays within the requested width (plus the
        // fixed safety margin); it no longer overflows or shrinks the glyphs.
        Assert.InRange(wrapped.ContentSize.Width, 0, 200 + 4);
    }

    [Fact]
    public void LongLine_NeverExceedsTwoRows()
    {
        var line = CreateLine(new string('歌', 30));
        var animation = CreateAnimation(perspective3D: false);

        var plan = BuildLinePlan(
            line,
            CreateStyle(),
            animation,
            maxContentWidthDip: 200,
            maxRows: 2);

        Assert.True(plan.Glyphs.Select(glyph => glyph.Top).Distinct().Count() <= 2);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void WrappedRows_AreShiftedHorizontally(int seed)
    {
        var line = CreateLine(new string('歌', 20));
        var animation = CreateAnimation(perspective3D: false);
        var style = CreateStyle() with { GlyphSizeSeed = seed };

        var plan = BuildLinePlan(
            line,
            style,
            animation,
            maxContentWidthDip: 200,
            maxRows: 2);

        var rows = plan.Glyphs
            .GroupBy(glyph => glyph.Top)
            .OrderBy(group => group.Key)
            .ToList();
        Assert.Equal(2, rows.Count);

        var firstRowLeft = rows[0].Min(glyph => glyph.Left);
        var secondRowLeft = rows[1].Min(glyph => glyph.Left);

        // Opposite sides with at least 12 DIP each and at most 32 DIP each.
        var separation = Math.Abs(firstRowLeft - secondRowLeft);
        Assert.True(separation >= 2 * 12 - 1e-6);
        Assert.True(separation <= 2 * 32 + 1e-6);
    }

    private static void AssertContentCornersInside(LineLayoutPlan plan)
    {
        var content = new Rect(plan.PlaneMarginX, plan.PlaneMarginY, plan.LayoutWidth, plan.LayoutHeight);
        Point[] corners =
        [
            content.TopLeft,
            content.TopRight,
            content.BottomRight,
            content.BottomLeft,
        ];

        foreach (var corner in corners)
        {
            var mapped = MapPlanePoint(plan.PlaneToWindow, corner);
            Assert.InRange(mapped.X, Safety - 1e-6, plan.ContentSize.Width - Safety + 1e-6);
            Assert.InRange(mapped.Y, Safety - 1e-6, plan.ContentSize.Height - Safety + 1e-6);
        }
    }

    private static Rect LayoutRectInWindow(LineLayoutPlan plan)
    {
        var left = plan.PlaneMarginX;
        var top = plan.PlaneMarginY;
        Point[] corners =
        [
            MapPlanePoint(plan.PlaneToWindow, new Point(left, top)),
            MapPlanePoint(plan.PlaneToWindow, new Point(left + plan.LayoutWidth, top)),
            MapPlanePoint(plan.PlaneToWindow, new Point(left + plan.LayoutWidth, top + plan.LayoutHeight)),
            MapPlanePoint(plan.PlaneToWindow, new Point(left, top + plan.LayoutHeight)),
        ];
        var minX = corners.Min(point => point.X);
        var minY = corners.Min(point => point.Y);
        var maxX = corners.Max(point => point.X);
        var maxY = corners.Max(point => point.Y);
        return new Rect(minX, minY, maxX - minX, maxY - minY);
    }

    private static Point[] ProjectLayoutCorners(LineLayoutPlan plan)
    {
        var left = plan.PlaneMarginX;
        var top = plan.PlaneMarginY;
        var right = left + plan.LayoutWidth;
        var bottom = top + plan.LayoutHeight;

        return
        [
            MapPlanePoint(plan.PlaneToWindow, new Point(left, top)),
            MapPlanePoint(plan.PlaneToWindow, new Point(right, top)),
            MapPlanePoint(plan.PlaneToWindow, new Point(right, bottom)),
            MapPlanePoint(plan.PlaneToWindow, new Point(left, bottom)),
        ];
    }

    private static void AssertProjectedContentInside(LineLayoutPlan plan, PerspectivePose pose)
    {
        var matrix = PerspectiveProjection.BuildPlaneToWindow(plan, pose);
        var content = new Rect(plan.PlaneMarginX, plan.PlaneMarginY, plan.LayoutWidth, plan.LayoutHeight);
        Point[] corners =
        [
            content.TopLeft,
            content.TopRight,
            content.BottomRight,
            content.BottomLeft,
        ];

        foreach (var corner in corners)
        {
            var projected = matrix.Transform(new Point4D(corner.X, corner.Y, 0, 1));
            Assert.True(
                projected.W > 0,
                $"Pose ({pose.YawDegrees}, {pose.PitchDegrees}): corner ({corner.X}, {corner.Y}) fell behind the eye.");

            var x = projected.X / projected.W;
            var y = projected.Y / projected.W;
            Assert.InRange(
                x,
                Safety - 1e-6,
                plan.ContentSize.Width - Safety + 1e-6);
            Assert.InRange(
                y,
                Safety - 1e-6,
                plan.ContentSize.Height - Safety + 1e-6);
        }
    }

    /// <summary>
    /// Independent dense check of the mouse envelope: walks the reachable
    /// cursor square (proximity 1) on a fine grid through the production
    /// <see cref="PerspectiveLayout.Compose"/> + per-frame matrix path and
    /// verifies every projected content corner stays inside the content box.
    /// Does not reuse <see cref="PerspectiveLayout.EnvelopePoses"/>.
    /// </summary>
    private static void AssertEveryCursorSampleInsideContent(
        LineLayoutPlan plan,
        double yawMax,
        double pitchMax,
        int steps,
        double mouseDeltaRatio = 0.3)
    {
        var content = new Rect(plan.PlaneMarginX, plan.PlaneMarginY, plan.LayoutWidth, plan.LayoutHeight);
        Point[] corners =
        [
            content.TopLeft,
            content.TopRight,
            content.BottomRight,
            content.BottomLeft,
        ];

        for (var i = 0; i <= steps; i++)
        {
            var horizontal = -1 + 2.0 * i / steps;
            for (var j = 0; j <= steps; j++)
            {
                var vertical = -1 + 2.0 * j / steps;
                var pose = PerspectiveLayout.Compose(
                    plan.BasePose,
                    yawMax,
                    pitchMax,
                    horizontal,
                    vertical,
                    1,
                    mouseDeltaRatio);
                var matrix = PerspectiveProjection.BuildPlaneToWindow(plan, pose);
                foreach (var corner in corners)
                {
                    var projected = matrix.Transform(new Point4D(corner.X, corner.Y, 0, 1));
                    Assert.True(
                        projected.W > 0,
                        $"Pose ({pose.YawDegrees}, {pose.PitchDegrees}) put a content corner behind the eye.");
                    var x = projected.X / projected.W;
                    var y = projected.Y / projected.W;
                    Assert.InRange(
                        x,
                        Safety - 1e-6,
                        plan.ContentSize.Width - Safety + 1e-6);
                    Assert.InRange(
                        y,
                        Safety - 1e-6,
                        plan.ContentSize.Height - Safety + 1e-6);
                }
            }
        }
    }

    private static void AssertMatricesEqual(Matrix3D expected, Matrix3D actual, int precision)
    {
        Assert.Equal(expected.M11, actual.M11, precision);
        Assert.Equal(expected.M12, actual.M12, precision);
        Assert.Equal(expected.M13, actual.M13, precision);
        Assert.Equal(expected.M14, actual.M14, precision);
        Assert.Equal(expected.M21, actual.M21, precision);
        Assert.Equal(expected.M22, actual.M22, precision);
        Assert.Equal(expected.M23, actual.M23, precision);
        Assert.Equal(expected.M24, actual.M24, precision);
        Assert.Equal(expected.M31, actual.M31, precision);
        Assert.Equal(expected.M32, actual.M32, precision);
        Assert.Equal(expected.M33, actual.M33, precision);
        Assert.Equal(expected.M34, actual.M34, precision);
        Assert.Equal(expected.OffsetX, actual.OffsetX, precision);
        Assert.Equal(expected.OffsetY, actual.OffsetY, precision);
        Assert.Equal(expected.OffsetZ, actual.OffsetZ, precision);
        Assert.Equal(expected.M44, actual.M44, precision);
    }

    private static Point MapPlanePoint(Matrix3D planeToWindow, Point point)
    {
        var projected = planeToWindow.Transform(new Point4D(point.X, point.Y, 0, 1));
        var w = Math.Abs(projected.W) < 1e-9 ? 1 : projected.W;
        return new Point(projected.X / w, projected.Y / w);
    }

    private static LineLayoutPlan BuildLinePlan(
        LyricLine line,
        LineStyle style,
        AnimationSettings animation,
        TranslationStyle? translation = null,
        bool motionAllowed = false,
        double maxContentWidthDip = 0,
        int maxRows = 0,
        Random? random = null) =>
        LineLayoutBuilder.Build(
            line,
            style,
            new GlyphBitmapCache(),
            animation,
            translation,
            new TextMeasurer(),
            random ?? new Random(1234),
            motionAllowed,
            maxContentWidthDip,
            maxRows);

    /// <summary>
    /// Deterministic random stream for layout tests: <see cref="NextDouble"/>
    /// returns the listed values in order and <c>0.5</c> afterwards, so the
    /// random base pose (intensity, direction sign, roll) can be pinned exactly.
    /// </summary>
    private sealed class SequenceRandom(double[] draws) : Random
    {
        private int _index;

        public override double NextDouble() =>
            _index < draws.Length ? draws[_index++] : 0.5;
    }

    private static LyricLine CreateLine(string text, string? translation = null) => new(
        TimeSpan.Zero,
        TimeSpan.FromSeconds(5),
        text,
        translation,
        text.Select(character => new LyricUnit(character.ToString(), TimeSpan.Zero, false)).ToArray());

    private static LineStyle CreateStyle() => new(
        "Segoe UI",
        28,
        FontWeights.Normal,
        Colors.White,
        Colors.Black,
        0,
        0,
        1,
        false,
        Array.Empty<Color>(),
        0,
        0)
    {
        DpiScale = 1,
    };

    private static GlyphStyle CreateGlyphStyle(LineStyle style) => new(
        style.FontFamily,
        style.FontSize,
        style.Weight,
        style.BaseColor,
        style.OutlineColor,
        style.OutlineThickness,
        style.GlowStrength,
        style.DpiScale);

    private static AnimationSettings CreateAnimation(
        bool perspective3D = false,
        double floatAmplitude = 0,
        double shakeAmplitude = 0,
        bool perspectiveParallax = false,
        double perspectiveStrength = 0.6,
        double jitterPixels = 0,
        double jitterDegrees = 0,
        double perspectiveParallaxAmount = 0.3) => new(
        Elastic: true,
        Rotate: false,
        FlyIn: true,
        Speed: 1,
        JitterPixels: jitterPixels,
        JitterDegrees: jitterDegrees,
        FadeOutMs: 200,
        Perspective3D: perspective3D,
        PerspectiveYawMax: 20,
        PerspectivePitchMax: 8,
        PerspectiveRollMax: 3,
        PerspectiveStrength: perspectiveStrength,
        FloatAmplitude: floatAmplitude,
        FloatSpeed: 1,
        ShakeAmplitude: shakeAmplitude,
        Mode: MotionMode.WholeLine,
        Exit: ExitEffect.Fade,
        GlitchBurstEffects: [],
        GlitchPersistentEffects: [],
        GlitchIntensity: 0.5,
        GlitchIntervalSeconds: 7,
        PerspectiveParallax: perspectiveParallax,
        PerspectiveParallaxAmount: perspectiveParallaxAmount);
}
