using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Media.Media3D;
using FloatingLyrics.App.Cover;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Cover;
using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Materials;
using FloatingLyrics.Core.Placement;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;

namespace FloatingLyrics.App.Settings.Stage;

/// <summary>
/// Renders the settings stage: a virtual 1280x720 screen composited with the
/// same <see cref="LineCompositor"/> the desktop overlay uses, then scaled into
/// the caller's <c>WriteableBitmap</c> back buffer. The stage owns a separate
/// 4 MB <see cref="GlyphBitmapCache"/> and never touches <see cref="OverlayManager"/>,
/// its frame clock or its surfaces. An idle frame (no active animation, no due
/// transition) returns false without writing a single byte, which is what keeps
/// the 30 fps timer cheap while the settings window is open. An active material
/// switches the stage to the glass preview: a built-in animated synthetic
/// backdrop replaces the transparent screen and every line goes through the
/// glass mask/overlay layers and the recipe-driven software glass fill, so the
/// acrylic/frosted look, the material strength and 封面取色 can be judged
/// without touching the real desktop.
/// </summary>
internal sealed class StageRenderer : IDisposable
{
    internal const int VirtualWidth = 1280;
    internal const int VirtualHeight = 720;

    private const long GlyphCacheBudget = 4L * 1024 * 1024;
    private const string SeedVariable = "FL_DETERMINISTIC_SEED";

    // Fixed fallback so rebuilding after a settings change never re-randomises
    // the line's placement or pose; the desktop overlay keeps its random default.
    private const int DefaultSeed = 0x5EED;

    private const int HoldMs = 6000;

    // ---- Synthetic stage backdrop + glass preview (ADR-0014, tickets #44/#46) ----
    // The stage previews the target glass look with the same Core recipe and
    // the same optical split the desktop glass presenter uses, over a built-in
    // synthetic backdrop instead of the real desktop:
    //  * the sharp backdrop is evaluated at half resolution and
    //    nearest-upscaled 2x (the aurora wallpaper's glow, ribbon, bokeh-orb
    //    and sparkle detail stays crisp behind and around the glass);
    //  * the blurred backdrop is evaluated at quarter resolution and blurred
    //    with a three-pass sliding-window box blur whose sigma is the desktop
    //    blur model: the DWM host-backdrop baseline the desktop fill sits on
    //    (equivalent σ ≈ 30 virtual px at 100%) combined in quadrature with the
    //    recipe's Win2D Gaussian supplement (BlurAmount DIPs), i.e.
    //    σ = sqrt(30² + BlurAmount²). The box blur is O(1) per pixel, so the
    //    baseline σ30 is as cheap as a small blur and acrylic vs frosted keep
    //    the desktop's blur ratio (≈ sqrt(900 + 3²) vs sqrt(900 + 18²));
    //  * the glass fill is the same neutral transfer as the desktop Win2D
    //    ColorMatrix: the blurred backdrop desaturated and contrast-compressed
    //    by the matte factor and lifted toward white by the luminosity share
    //    through the one shared GlassFillTransfer.Apply, masked by the fill
    //    coverage. No tint, highlight, refraction, dispersion or grain is
    //    added here;
    //  * every per-glyph optical layer - tint/haze, directional clear-coat
    //    highlight, inner edge refraction, chromatic dispersion fringe and
    //    colour-only grain - comes from the very same baked shell overlay the
    //    desktop path composites through LineCompositor.RenderGlass, so those
    //    layers match the desktop pixel for pixel. Only the backdrop itself is
    //    synthetic, and the heavy Gaussian is the software stand-in for the
    //    host backdrop plus Win2D blur.
    private const int SharpBackdropScale = 2;
    private const int SoftBackdropScale = 4;
    private const int SoftWidth = VirtualWidth / SoftBackdropScale;
    private const int SoftHeight = VirtualHeight / SoftBackdropScale;
    private const int SharpWidth = VirtualWidth / SharpBackdropScale;
    private const int SharpHeight = VirtualHeight / SharpBackdropScale;

    // Preview blur model: the DWM host-backdrop blur measured on the target
    // machine (equivalent σ ≈ 30 px) combined in quadrature with the recipe's
    // Win2D Gaussian supplement in DIPs (the 1280x720 stage is 100% DPI, so
    // 1 DIP = 1 virtual pixel). See GlassBlurSigma.
    internal const double DwmBackdropBlurSigma = 30.0;

    private static readonly PixelRect VirtualWorkArea = new(0, 0, VirtualWidth, VirtualHeight);
    private static readonly TimeSpan UnitInterval = TimeSpan.FromMilliseconds(LinePreparation.PreviewUnitIntervalMs);

    private static int _dustSkipLogged;

    private readonly int _pixelWidth;
    private readonly int _pixelHeight;
    private readonly GlyphBitmapCache _cache = new(GlyphCacheBudget);
    private readonly TextMeasurer _measurer = new();
    private readonly Action<string> _logInfo;
    private readonly Func<Point?>? _stageCursor;
    private readonly ICoverPaletteSource? _coverPaletteSource;
    private readonly List<Slot> _slots = [];

    private readonly Stopwatch _frameWatch = new();

    private AppConfig _config = AppConfig.CreateDefault();
    private Random _random = CreateRandom();
    private byte[]? _stage = new byte[VirtualWidth * VirtualHeight * 4];
    private bool _forceDegradedFrameForTests;
    private bool _lastFrameUsedPartialComposite;
    private byte[] _scratch = [];
    private byte[] _glassMask = [];
    private byte[]? _sharpBackdrop;
    private byte[]? _softBackdrop;
    private float[]? _softScratch;
    private float[]? _softScratch2;
    private StageBackdrop.Frame? _background;
    private double _lastFrameMs;
    private double _smoothedFrameMs;
    private bool _disposed;

    /// <param name="stageCursor">
    /// Optional source of the cursor position in virtual stage DIPs
    /// (1280x720). It is consulted at most once per <see cref="RenderFrame"/>
    /// and only while <see cref="AnimationConfig.PerspectiveParallax"/> is on
    /// and at least one slot listens to it; tests inject a fixed point, the
    /// settings view maps the real cursor into the virtual stage.
    /// </param>
    /// <param name="coverPaletteSource">
    /// Optional 封面调色板 source consulted while 封面取色 is on; a null source
    /// or null current palette previews with the 演示封面调色板.
    /// </param>
    internal StageRenderer(
        int pixelWidth,
        int pixelHeight,
        Action<string>? logInfo = null,
        Func<Point?>? stageCursor = null,
        ICoverPaletteSource? coverPaletteSource = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelWidth, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelHeight, 1);

        _pixelWidth = pixelWidth;
        _pixelHeight = pixelHeight;
        _logInfo = logInfo ?? (message => AppLog.Info(message));
        _stageCursor = stageCursor;
        _coverPaletteSource = coverPaletteSource;
    }

    /// <summary>Budget of the stage-owned glyph cache, exposed for the test.</summary>
    internal long GlyphCacheBudgetBytes => _cache.BudgetBytes;

    /// <summary>Bytes still held by the virtual stage buffer, exposed for the test.</summary>
    internal int StageBufferBytes => _stage?.Length ?? 0;

    /// <summary>
    /// Number of units already popped on the first slot, exposed so the test can
    /// prove the first-to-second unit gap is one interval, not two.
    /// </summary>
    internal int FirstLinePoppedUnits => _slots.Count == 0 ? 0 : _slots[0].NextUnitIndex;

    /// <summary>Sample currently shown by the first slot, exposed for the test.</summary>
    internal int FirstLineSampleIndex => _slots.Count == 0 ? -1 : _slots[0].SampleIndex;

    /// <summary>
    /// Visible lyric rect of a slot in virtual stage DIPs (surface anchor plus
    /// the transparent border plus the layout's visible rect), exposed for the
    /// test and for the cursor mapping.
    /// </summary>
    internal Rect VisibleRectOfSlot(int index) => VisibleRectOf(_slots[index]);

    /// <summary>True when the last rendered frame composited only one slot.</summary>
    internal bool LastFrameUsedPartialComposite => _lastFrameUsedPartialComposite;

    /// <summary>Forces the next frame to take the degraded path (tests only).</summary>
    internal void ForceDegradeNextFrameForTests() => _forceDegradedFrameForTests = true;

    /// <summary>
    /// Current mouse-parallax pose of a slot, exposed for the test so it can
    /// tell "no tilt" apart from "tilted by the cursor".
    /// </summary>
    internal PerspectivePose ParallaxPoseOfSlot(int index) => _slots[index].Parallax.Current;

    /// <summary>
    /// True while at least one line still animates, has not been presented
    /// since its last mutation, or its parallax pose still owes a frame. Does
    /// not account for due scheduled transitions, which <see cref="RenderFrame"/>
    /// also checks.
    /// </summary>
    internal bool NeedsFrame =>
        _slots.Any(slot =>
            slot.Timeline.HasActiveFrame
            || slot.Timeline.FrameVersion != slot.LastRenderedVersion
            || slot.Parallax.NeedsFrame
            || slot.ParallaxVersion != slot.LastComposedParallaxVersion);

    /// <summary>
    /// Rebuilds every slot for the current configuration, one slot per
    /// <see cref="LayoutConfig.MaxVisibleLines"/> (up to five), cycling the three
    /// samples. The random stream restarts from the fixed seed, so the same
    /// configuration always lays the stage out identically.
    /// </summary>
    /// <param name="config">Configuration to render.</param>
    /// <param name="preservePlayback">
    /// When true, keeps each slot's sample, popped-unit count and line start time
    /// so a style edit does not restart the animation. The exception is a change
    /// to <see cref="LayoutConfig.MaxVisibleLines"/>: the slot count changes, so
    /// the stage restarts from the first sample instead.
    /// </param>
    internal void Rebuild(AppConfig config, bool preservePlayback = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(config);

        // A rebuild changes every line, so the first frame afterwards must be a
        // full composite even if the previous frame had blown the budget.
        _lastFrameMs = 0;
        _smoothedFrameMs = 0;

        if (preservePlayback && CanPreservePlayback(config))
        {
            RebuildPreservingPlayback(config);
            return;
        }

        RebuildFromScratch(config);
    }

    private bool CanPreservePlayback(AppConfig config) =>
        _slots.Count > 0
        && _slots.Count == Math.Clamp(config.Layout.MaxVisibleLines, 1, 5);

    private void RebuildFromScratch(AppConfig config)
    {
        _config = config.Clone();
        _random = CreateRandom();
        _slots.Clear();
        _scratch = [];

        // One slot per visible line; the three samples repeat when the user asks
        // for more than three lines, so the layout setting is always reflected.
        var count = Math.Clamp(_config.Layout.MaxVisibleLines, 1, 5);
        for (var i = 0; i < count; i++)
        {
            var slot = new Slot { SampleIndex = i % StagePreviewLines.Samples.Count };
            Prepare(slot, _config);
            _slots.Add(slot);
        }

        LogDustSkipIfNeeded(_config);
    }

    private void RebuildPreservingPlayback(AppConfig config)
    {
        var states = new SlotPlaybackState[_slots.Count];
        for (var i = 0; i < _slots.Count; i++)
        {
            states[i] = Capture(_slots[i]);
        }

        _config = config.Clone();
        _random = CreateRandom();
        _slots.Clear();
        _scratch = [];

        for (var i = 0; i < states.Length; i++)
        {
            var slot = new Slot { SampleIndex = states[i].SampleIndex };
            Prepare(slot, _config);
            Restore(slot, states[i]);
            _slots.Add(slot);
        }

        LogDustSkipIfNeeded(_config);
    }

    /// <summary>
    /// Advances the stage to <paramref name="now"/> and, when something changed,
    /// composites the lines into the virtual screen and scales it into
    /// <paramref name="target"/>. Returns false without touching the buffer when
    /// no line is active and no scheduled transition is due.
    /// </summary>
    internal bool RenderFrame(TimeSpan now, double deltaSeconds, Span<byte> target, int stride)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (stride < _pixelWidth * 4)
        {
            throw new ArgumentOutOfRangeException(
                nameof(stride),
                stride,
                "The stride is smaller than the target width.");
        }

        if (target.Length < stride * _pixelHeight)
        {
            throw new ArgumentException("The target is smaller than its pixel size.", nameof(target));
        }

        // Feed this frame's cursor into every listening line before asking
        // whether anything changed: a cursor that entered the influence zone
        // is exactly what wakes an otherwise idle stage, and one that left the
        // stage clears the target so the pose glides back to its base.
        UpdateParallaxTargets();

        if (!NeedsRender(now))
        {
            return false;
        }

        _frameWatch.Restart();

        // Design doc section 8.4: when the previous frame blew the 8 ms budget,
        // this frame composites only the line that changed the most so the
        // desktop overlay's 16 ms clock keeps its slot on the UI thread.
        // The glass preview must always recompose the whole stage: its synthetic
        // backdrop is animated, so a partial frame would repaint one slot's
        // rectangle with a newer backdrop over older pixels elsewhere, which
        // users see as extra backdrop patches stacking up with every new line.
        var forcedDegrade = _forceDegradedFrameForTests;
        _forceDegradedFrameForTests = false;
        var degradeTarget = !HasGlassPreview
            && (forcedDegrade || StageFrameBudget.ShouldDegrade(_lastFrameMs, _smoothedFrameMs))
            ? SelectMostChangedSlot()
            : null;
        _lastFrameUsedPartialComposite = degradeTarget is not null;

        var stage = _stage ?? throw new ObjectDisposedException(nameof(StageRenderer));

        foreach (var slot in _slots)
        {
            Advance(slot, now);
        }

        // Mouse parallax only swaps the projection matrix for this frame; the
        // layout, the baked glyphs and the surface size stay untouched. A pose
        // change bumps the slot's parallax version so the composite below and
        // the next NeedsRender agree on what has been drawn.
        foreach (var slot in _slots)
        {
            // Exiting/fading lines never tilt: their pose was reset when the
            // exit began and they keep the plain base matrix.
            if (slot.State != SlotState.Exiting && slot.Parallax.Advance(deltaSeconds))
            {
                slot.ParallaxVersion++;
            }
        }

        foreach (var slot in _slots)
        {
            slot.LastSample = slot.Timeline.Sample(now, deltaSeconds);
        }

        ComposeStage(stage, degradeTarget, now);
        ScaleBilinear(
            stage,
            VirtualWidth,
            VirtualHeight,
            target,
            _pixelWidth,
            _pixelHeight,
            stride);

        if (degradeTarget is null)
        {
            foreach (var slot in _slots)
            {
                slot.LastRenderedVersion = slot.Timeline.FrameVersion;
            }
        }
        else
        {
            // The skipped lines keep their old version, so the next frame picks
            // them up once the budget recovers.
            degradeTarget.LastRenderedVersion = degradeTarget.Timeline.FrameVersion;
        }

        _frameWatch.Stop();
        var frameMs = _frameWatch.Elapsed.TotalMilliseconds;
        _lastFrameMs = frameMs;
        _smoothedFrameMs = StageFrameBudget.Smooth(_smoothedFrameMs, frameMs);

        return true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _slots.Clear();
        _scratch = [];
        _glassMask = [];

        // Drop the ~3.6 MB virtual screen now instead of waiting for the finalizer
        // or the next GC; the settings window may stay closed for a long time.
        _stage = null;
        _sharpBackdrop = null;
        _softBackdrop = null;
        _softScratch = null;
        _background = null;
        _cache.Clear();
    }

    /// <summary>
    /// Bilinear scale of a top-down premultiplied BGRA32 buffer into another
    /// top-down premultiplied buffer. Both use the same row order, so the result
    /// is never vertically flipped. Channels are clamped to alpha to keep the
    /// premultiplied invariant after rounding.
    /// </summary>
    internal static void ScaleBilinear(
        ReadOnlySpan<byte> source,
        int sourceWidth,
        int sourceHeight,
        Span<byte> target,
        int targetWidth,
        int targetHeight,
        int stride)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sourceWidth, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(sourceHeight, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(targetWidth, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(targetHeight, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(stride, targetWidth * 4);

        if (source.Length < sourceWidth * sourceHeight * 4)
        {
            throw new ArgumentException("The source is smaller than its pixel size.", nameof(source));
        }

        if (target.Length < stride * targetHeight)
        {
            throw new ArgumentException("The target is smaller than its pixel size.", nameof(target));
        }

        var scaleX = (double)sourceWidth / targetWidth;
        var scaleY = (double)sourceHeight / targetHeight;

        // Fixed-point (8-bit) weights with the x table hoisted out of the row
        // loop: a full-stage scale is the hot path of an active frame.
        const int one = 256;
        var x0s = ArrayPool<int>.Shared.Rent(targetWidth);
        var x1s = ArrayPool<int>.Shared.Rent(targetWidth);
        var fractions = ArrayPool<int>.Shared.Rent(targetWidth);
        try
        {
            for (var x = 0; x < targetWidth; x++)
            {
                var sampleX = (x + 0.5) * scaleX - 0.5;
                var x0 = (int)Math.Floor(sampleX);
                var tx = sampleX - x0;
                if (x0 < 0)
                {
                    x0 = 0;
                    tx = 0;
                }
                else if (x0 >= sourceWidth)
                {
                    x0 = sourceWidth - 1;
                    tx = 0;
                }

                x0s[x] = x0;
                x1s[x] = Math.Min(x0 + 1, sourceWidth - 1);
                fractions[x] = (int)Math.Round(tx * one);
            }

            for (var y = 0; y < targetHeight; y++)
            {
                var sampleY = (y + 0.5) * scaleY - 0.5;
                var y0 = (int)Math.Floor(sampleY);
                var ty = sampleY - y0;
                if (y0 < 0)
                {
                    y0 = 0;
                    ty = 0;
                }
                else if (y0 >= sourceHeight)
                {
                    y0 = sourceHeight - 1;
                    ty = 0;
                }

                var y1 = Math.Min(y0 + 1, sourceHeight - 1);
                var wy0 = one - (int)Math.Round(ty * one);
                var wy1 = one - wy0;
                var row0 = y0 * sourceWidth * 4;
                var row1 = y1 * sourceWidth * 4;
                var destinationRow = y * stride;

                for (var x = 0; x < targetWidth; x++)
                {
                    var x0 = x0s[x];
                    var x1 = x1s[x];
                    var wx0 = one - fractions[x];
                    var wx1 = fractions[x];

                    var i00 = row0 + x0 * 4;
                    var i10 = row0 + x1 * 4;
                    var i01 = row1 + x0 * 4;
                    var i11 = row1 + x1 * 4;

                    var w00 = wx0 * wy0;
                    var w10 = wx1 * wy0;
                    var w01 = wx0 * wy1;
                    var w11 = wx1 * wy1;

                    var alpha = (source[i00 + 3] * w00 + source[i10 + 3] * w10
                        + source[i01 + 3] * w01 + source[i11 + 3] * w11 + 32768) >> 16;

                    var index = destinationRow + x * 4;
                    if (alpha == 0)
                    {
                        target[index] = 0;
                        target[index + 1] = 0;
                        target[index + 2] = 0;
                        target[index + 3] = 0;
                        continue;
                    }

                    var blue = (source[i00] * w00 + source[i10] * w10
                        + source[i01] * w01 + source[i11] * w11 + 32768) >> 16;
                    var green = (source[i00 + 1] * w00 + source[i10 + 1] * w10
                        + source[i01 + 1] * w01 + source[i11 + 1] * w11 + 32768) >> 16;
                    var red = (source[i00 + 2] * w00 + source[i10 + 2] * w10
                        + source[i01 + 2] * w01 + source[i11 + 2] * w11 + 32768) >> 16;

                    target[index] = (byte)Math.Min(blue, alpha);
                    target[index + 1] = (byte)Math.Min(green, alpha);
                    target[index + 2] = (byte)Math.Min(red, alpha);
                    target[index + 3] = (byte)alpha;
                }
            }
        }
        finally
        {
            ArrayPool<int>.Shared.Return(x0s);
            ArrayPool<int>.Shared.Return(x1s);
            ArrayPool<int>.Shared.Return(fractions);
        }
    }

    private static Random CreateRandom()
    {
        var value = Environment.GetEnvironmentVariable(SeedVariable);
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seed)
            ? new Random(seed)
            : new Random(DefaultSeed);
    }

    private void LogDustSkipIfNeeded(AppConfig config)
    {
        var effects = config.Animation.ExitEffects;
        var hasDust = effects is { Count: > 0 }
            ? effects.Contains(ExitEffect.Dust)
            : config.Animation.ExitEffect == ExitEffect.Dust;
        if (hasDust && Interlocked.Exchange(ref _dustSkipLogged, 1) == 0)
        {
            _logInfo(
                "Stage renderer skips the dust exit effect: it depends on the overlay's particle pipeline.");
        }
    }

    private void Prepare(Slot slot, AppConfig config)
    {
        var sample = StagePreviewLines.Samples[slot.SampleIndex];
        var line = PreviewLineFactory.Create(sample.Text, sample.Translation);
        var motionAllowed = SystemParameters.ClientAreaAnimation;
        // The stage always previews the target glass look for an active
        // material, even when this machine cannot run real glass (the settings
        // panel reports that fallback separately). Standard and zero strength
        // still resolve to Standard through the same policy.
        var plan = LinePreparation.Plan(
            line,
            slot.SampleIndex,
            config,
            dpiScale: 1.0,
            VirtualWorkArea,
            _cache,
            _measurer,
            _random,
            motionAllowed,
            ResolveCoverPalette(config),
            materialCapabilities: GlyphMaterialCapabilities.GlassReady);
        var size = LinePreparation.SurfaceSize(plan.Plan, dpiScale: 1.0);

        slot.Line = line;
        slot.Plan = plan.Plan;
        slot.Glass = plan.Plan.HasGlassLayers;
        slot.Recipe = plan.Style.Recipe;
        slot.Compositor = new LineCompositor(size.PixelWidth, size.PixelHeight);
        slot.Width = size.PixelWidth;
        slot.Height = size.PixelHeight;
        slot.OffsetX = size.OffsetX;
        slot.OffsetY = size.OffsetY;
        slot.StyleOpacity = plan.StyleOpacity;
        slot.Timeline = new LineAnimationTimeline(
            plan.Plan,
            plan.Animation,
            motionAllowed,
            _random.Next(),
            musicEnergy: null,
            MusicReactiveOptions.Disabled,
            line);
        // Every rebuild starts the line at its layout pose: the parallax
        // motion is born at the base pose, so no stale tilt survives a style
        // change.
        slot.Parallax = new ParallaxMotion(plan.Plan, plan.Animation);
        slot.ParallaxVersion = 0;
        slot.LastComposedParallaxVersion = 0;
        slot.Anchor = Place(slot, config);
        slot.LastRenderedVersion = -1;
        slot.LastSample = null;
        slot.State = SlotState.PendingStart;
        slot.NextUnitIndex = 0;
        slot.NextUnitAt = TimeSpan.MinValue;
        slot.HoldUntil = TimeSpan.MaxValue;
        slot.StartedAt = null;
        slot.ExitStartedAt = null;
        slot.ExitEffect = null;
        slot.LastCompositeBounds = null;

        EnsureScratch(slot.Width, slot.Height);
    }

    private static SlotPlaybackState Capture(Slot slot) => new(
        slot.SampleIndex,
        slot.NextUnitIndex,
        slot.StartedAt,
        slot.State,
        slot.ExitStartedAt,
        slot.ExitEffect);

    /// <summary>
    /// The palette handed to the line preparation: while 封面取色 is on the
    /// source's current palette, or the 演示封面调色板 when the source has none;
    /// while it is off null keeps the manual colour path.
    /// </summary>
    private CoverPalette? ResolveCoverPalette(AppConfig config) =>
        config.Appearance.CoverTint
            ? _coverPaletteSource?.Current ?? DemoCoverPalette.Default
            : null;

    /// <summary>
    /// Replays the pops of a rebuilt slot at their original due times so the
    /// glyphs that were already visible stay visible and in-progress pops resume
    /// instead of starting over.
    /// </summary>
    private void Restore(Slot slot, SlotPlaybackState state)
    {
        slot.SampleIndex = state.SampleIndex;
        if (state.StartedAt is not { } started || state.State == SlotState.PendingStart)
        {
            slot.State = SlotState.PendingStart;
            return;
        }

        var firstPop = started - UnitInterval;
        var popped = Math.Min(state.NextUnitIndex, slot.Line.Units.Count);
        for (var unit = 0; unit < popped; unit++)
        {
            slot.Timeline.Pop(unit, animate: true, firstPop + UnitInterval * unit);
        }

        slot.Timeline.ShowTranslation(firstPop);
        slot.StartedAt = started;
        slot.NextUnitIndex = popped;

        // A split-mode change can shrink the unit count below the preserved pop
        // index; treat that as a completed line instead of a stuck Popping slot.
        var targetState = state.State == SlotState.Popping && popped >= slot.Line.Units.Count
            ? SlotState.Holding
            : state.State;

        switch (targetState)
        {
            case SlotState.Popping:
                slot.State = SlotState.Popping;
                slot.NextUnitAt = firstPop + UnitInterval * popped;
                break;

            case SlotState.Holding:
                slot.State = SlotState.Holding;
                slot.NextUnitAt = firstPop + UnitInterval * popped;
                slot.HoldUntil = slot.Line.Units.Count == 0
                    ? started + TimeSpan.FromMilliseconds(HoldMs)
                    : firstPop
                        + UnitInterval * (slot.Line.Units.Count - 1)
                        + TimeSpan.FromMilliseconds(HoldMs);
                break;

            case SlotState.Exiting:
                slot.State = SlotState.Exiting;
                slot.ExitStartedAt = state.ExitStartedAt ?? started;
                var effect = state.ExitEffect ?? PickExitEffect();
                slot.Timeline.BeginExit(
                    effect,
                    Math.Max(0, _config.Animation.FadeOutMs),
                    slot.ExitStartedAt.Value);
                break;
        }

        slot.LastRenderedVersion = -1;
        slot.LastSample = null;
    }

    private PixelRect Place(Slot slot, AppConfig config)
    {
        IReadOnlyList<PixelRect> occupied = config.Layout.AvoidOverlap
            ? _slots
                .Where(other => !ReferenceEquals(other, slot))
                .Select(other => other.Anchor)
                .ToList()
            : Array.Empty<PixelRect>();

        return LinePlacement.Place(slot.Plan, dpiScale: 1.0, config, VirtualWorkArea, occupied, _random);
    }

    private void EnsureScratch(int width, int height)
    {
        var needed = width * height * 4;
        if (_scratch.Length < needed)
        {
            _scratch = new byte[needed];
        }

        if (_glassMask.Length < needed)
        {
            _glassMask = new byte[needed];
        }
    }

    /// <summary>
    /// True while the stage previews a material: the synthetic backdrop moves
    /// with render time, so every frame has something new to show.
    /// </summary>
    private bool HasGlassPreview => _slots.Any(slot => slot.Glass);

    private bool NeedsRender(TimeSpan now)
    {
        if (HasGlassPreview)
        {
            return true;
        }

        foreach (var slot in _slots)
        {
            if (slot.State == SlotState.PendingStart
                || slot.Timeline.HasActiveFrame
                || slot.Timeline.FrameVersion != slot.LastRenderedVersion
                || HasDueEvent(slot, now)
                || slot.Parallax.NeedsFrame
                || slot.ParallaxVersion != slot.LastComposedParallaxVersion)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Samples the virtual-stage cursor at most once and hands every listening
    /// slot its cursor in that slot's window-content DIPs: the slot's surface
    /// sits at <c>Anchor</c> in the virtual stage and the content starts after
    /// the transparent border (<c>OffsetX</c>/<c>OffsetY</c>), both in virtual
    /// DIPs because the stage renders at dpi 1. Nothing — not even a cursor
    /// read — happens while the switch is off, the stage has no slots or no
    /// source was supplied. A null sample (cursor outside the stage layer, or
    /// a failed read) clears the target so the line returns to its base pose;
    /// slots that are exiting ignore the cursor entirely.
    /// </summary>
    private void UpdateParallaxTargets()
    {
        if (_stageCursor is null || _slots.Count == 0 || !_config.Animation.PerspectiveParallax)
        {
            return;
        }

        var sampled = false;
        Point? cursor = null;
        foreach (var slot in _slots)
        {
            if (!slot.Parallax.Active || slot.State == SlotState.Exiting)
            {
                continue;
            }

            if (!sampled)
            {
                sampled = true;
                cursor = ReadStageCursor();
            }

            if (cursor is { } position)
            {
                slot.Parallax.SetCursor(
                    position.X - (slot.Anchor.X + slot.OffsetX),
                    position.Y - (slot.Anchor.Y + slot.OffsetY));
            }
            else
            {
                slot.Parallax.ClearCursor();
            }
        }
    }

    private Point? ReadStageCursor()
    {
        try
        {
            return _stageCursor!();
        }
        catch (Exception ex)
        {
            _logInfo($"Stage cursor sampling failed: {ex.Message}");
            return null;
        }
    }

    private static Rect VisibleRectOf(Slot slot)
    {
        var visible = slot.Plan.VisibleRectDip;
        return new Rect(
            slot.Anchor.X + slot.OffsetX + visible.X,
            slot.Anchor.Y + slot.OffsetY + visible.Y,
            visible.Width,
            visible.Height);
    }

    private static bool HasDueEvent(Slot slot, TimeSpan now) => slot.State switch
    {
        SlotState.Popping => now >= slot.NextUnitAt,
        SlotState.Holding => now >= slot.HoldUntil,
        SlotState.Exiting => slot.Timeline.ExitCompleted(now),
        _ => false,
    };

    private void Advance(Slot slot, TimeSpan now)
    {
        if (slot.State == SlotState.PendingStart)
        {
            StartLine(slot, now);
        }

        while (slot.State == SlotState.Popping
            && slot.NextUnitIndex < slot.Line.Units.Count
            && now >= slot.NextUnitAt)
        {
            var due = slot.NextUnitAt;
            slot.Timeline.Pop(slot.NextUnitIndex, animate: true, due);
            slot.NextUnitIndex++;

            if (slot.NextUnitIndex >= slot.Line.Units.Count)
            {
                slot.State = SlotState.Holding;
                slot.HoldUntil = due + TimeSpan.FromMilliseconds(HoldMs);
            }
            else
            {
                slot.NextUnitAt = due + UnitInterval;
            }
        }

        if (slot.State == SlotState.Holding && now >= slot.HoldUntil)
        {
            BeginExit(slot, now);
        }

        if (slot.State == SlotState.Exiting && slot.Timeline.ExitCompleted(now))
        {
            StartNextLine(slot, now);
        }
    }

    private void StartLine(Slot slot, TimeSpan now)
    {
        slot.LastSample = null;
        slot.StartedAt = now;

        // The first unit starts one interval early so the very first frame the
        // stage shows already has visible ink; the remaining units pop on the
        // same 120 ms cadence as the desktop preview.
        var firstPop = now - UnitInterval;
        if (slot.Line.Units.Count > 0)
        {
            slot.Timeline.Pop(0, animate: true, firstPop);
            slot.NextUnitIndex = 1;
        }
        else
        {
            slot.NextUnitIndex = 0;
        }

        slot.Timeline.ShowTranslation(firstPop);

        if (slot.NextUnitIndex >= slot.Line.Units.Count)
        {
            slot.State = SlotState.Holding;
            slot.HoldUntil = now + TimeSpan.FromMilliseconds(HoldMs);
        }
        else
        {
            slot.State = SlotState.Popping;

            // The first unit started one interval early, so the second unit is
            // due now, exactly one interval after the first. Using now + interval
            // here would open a 240 ms gap between the first two glyphs.
            slot.NextUnitAt = firstPop + UnitInterval;
        }
    }

    private void BeginExit(Slot slot, TimeSpan now)
    {
        var fadeMs = Math.Max(0, _config.Animation.FadeOutMs);
        if (fadeMs == 0)
        {
            StartNextLine(slot, now);
            return;
        }

        var effect = PickExitEffect();
        slot.ExitEffect = effect;
        slot.ExitStartedAt = now;
        slot.Timeline.BeginExit(effect, fadeMs, now);
        slot.State = SlotState.Exiting;

        // Fade-out and exit copies never participate in mouse parallax
        // (mirroring the desktop fading copy's applyParallax: false): drop the
        // tilt so the exit starts from the line's base pose.
        slot.Parallax.Reset();
    }

    private ExitEffect PickExitEffect()
    {
        // The stage has no particle pipeline, so dust is never picked; every
        // other configured effect still plays.
        var configured = _config.Animation.ExitEffects;
        var candidates = new List<ExitEffect>(configured?.Count ?? 0);
        if (configured is not null)
        {
            foreach (var effect in configured)
            {
                if (effect != ExitEffect.Dust)
                {
                    candidates.Add(effect);
                }
            }
        }

        if (candidates.Count > 0)
        {
            return candidates[_random.Next(candidates.Count)];
        }

        var fallback = _config.Animation.ExitEffect;
        return fallback == ExitEffect.Dust ? ExitEffect.Fade : fallback;
    }

    private void StartNextLine(Slot slot, TimeSpan now)
    {
        slot.SampleIndex = (slot.SampleIndex + 1) % StagePreviewLines.Samples.Count;
        Prepare(slot, _config);
        StartLine(slot, now);
    }

    private void ComposeStage(byte[] stage, Slot? only, TimeSpan now)
    {
        var glassPreview = HasGlassPreview;
        if (glassPreview)
        {
            // Never take the partial-slot path while the animated synthetic
            // backdrop is visible: refresh the whole stage so no slot rectangle
            // can stamp another layer of backdrop over older pixels.
            only = null;

            // The synthetic backdrop is a pure function of the render time, so
            // the animation pauses with the stage clock.
            _background = StageBackdrop.Create(now.TotalSeconds);
            PrepareBackdrops();
        }

        if (only is null)
        {
            if (glassPreview)
            {
                FillSharpBackdrop(stage, 0, 0, VirtualWidth, VirtualHeight);
            }
            else
            {
                Array.Clear(stage);
            }
        }

        foreach (var slot in _slots)
        {
            if (only is not null && !ReferenceEquals(slot, only))
            {
                continue;
            }

            if (slot.LastSample is null)
            {
                continue;
            }

            // A degraded frame keeps the other lines from the previous frame.
            // The one redrawn slot gets its own rectangle refreshed so its old
            // ink never accumulates: the transparent clear for Standard and
            // fallback styles, a fresh backdrop for the glass preview.
            if (only is not null)
            {
                if (slot.Glass && glassPreview)
                {
                    var rect = SlotStageRect(slot);
                    FillSharpBackdrop(stage, rect.Left, rect.Top, rect.Right, rect.Bottom);
                }
                else if (slot.LastCompositeBounds is { } previous)
                {
                    ClearBounds(stage, previous);
                }
            }

            var length = slot.Width * slot.Height * 4;

            // Mouse parallax replaces only the projection matrix for this
            // frame; an inactive line - and an exiting/fading one, which must
            // not tilt - keeps the plan's own base matrix (null).
            Matrix3D? planeToWindow = slot.State != SlotState.Exiting && slot.Parallax.Active
                ? slot.Parallax.PlaneToWindow
                : null;
            if (slot.Glass)
            {
                // Glass preview: the compositor produces the fill mask and the
                // shell overlay with identical transforms, then the stage
                // builds the glass fill from the synthetic backdrop behind the
                // mask and lays the overlay on top.
                var overlay = _scratch.AsSpan(0, length);
                var mask = _glassMask.AsSpan(0, length);
                slot.Compositor.RenderGlass(
                    mask,
                    slot.Width * 4,
                    overlay,
                    slot.Width * 4,
                    slot.Plan,
                    slot.LastSample,
                    dpiScale: 1.0,
                    surfaceOpacity: slot.StyleOpacity,
                    offsetX: slot.OffsetX,
                    offsetY: slot.OffsetY,
                    planeToWindowOverride: planeToWindow);
                slot.LastCompositeBounds = CompositeGlass(
                    stage,
                    slot,
                    overlay,
                    mask,
                    (int)Math.Round(slot.Anchor.X),
                    (int)Math.Round(slot.Anchor.Y));
            }
            else
            {
                var line = _scratch.AsSpan(0, length);
                slot.Compositor.Render(
                    line,
                    slot.Width * 4,
                    slot.Plan,
                    slot.LastSample,
                    dpiScale: 1.0,
                    surfaceOpacity: slot.StyleOpacity,
                    offsetX: slot.OffsetX,
                    offsetY: slot.OffsetY,
                    planeToWindowOverride: planeToWindow);
                slot.LastCompositeBounds = Composite(
                    stage,
                    line,
                    slot.Width,
                    slot.Height,
                    (int)Math.Round(slot.Anchor.X),
                    (int)Math.Round(slot.Anchor.Y));
            }

            slot.LastComposedParallaxVersion = slot.ParallaxVersion;
        }
    }

    /// <summary>
    /// Builds the two synthetic backdrop caches for the current frame: the
    /// sharp stage backdrop (half resolution, nearest-upscaled when painted)
    /// and the quarter-resolution backdrop blurred with the desktop blur model
    /// (DWM baseline plus the recipe's blur amount) for the glass fill. Both
    /// are rebuilt from the backdrop function every composed frame, so the
    /// glass always sees the current wallpaper.
    /// </summary>
    private void PrepareBackdrops()
    {
        var frame = _background!;
        _sharpBackdrop ??= new byte[SharpWidth * SharpHeight * 4];
        var sharp = _sharpBackdrop;

        // Sharp backdrop: evaluated at half resolution at each 2x2 block
        // centre and nearest-upscaled when painted, so the bokeh orbs and the
        // little light sparkles stay crisp around the glass.
        for (var hy = 0; hy < SharpHeight; hy++)
        {
            var y = hy * SharpBackdropScale + 0.5;
            var row = hy * SharpWidth * 4;
            for (var hx = 0; hx < SharpWidth; hx++)
            {
                StageBackdrop.Evaluate(frame, hx * SharpBackdropScale + 0.5, y, out var r, out var g, out var b);
                var index = row + hx * 4;
                sharp[index] = ToByte(b);
                sharp[index + 1] = ToByte(g);
                sharp[index + 2] = ToByte(r);
                sharp[index + 3] = 255;
            }
        }

        // Blurred backdrop: sampled at quarter resolution. The wallpaper's
        // gradient, glows, ribbons and bokeh orbs are far wider than the 4 px
        // sample spacing and survive it unchanged; the tiny light sparkles
        // (radius 4–8.5 px) are only one or two samples wide at that spacing,
        // exactly the kind of glint the σ30 desktop blur baseline melts away.
        _softBackdrop ??= new byte[SoftWidth * SoftHeight * 4];
        var soft = _softBackdrop;
        for (var ly = 0; ly < SoftHeight; ly++)
        {
            var y = ly * SoftBackdropScale + 2.0;
            var row = ly * SoftWidth * 4;
            for (var lx = 0; lx < SoftWidth; lx++)
            {
                StageBackdrop.Evaluate(frame, lx * SoftBackdropScale + 2.0, y, out var r, out var g, out var b);
                var index = row + lx * 4;
                soft[index] = ToByte(b);
                soft[index + 1] = ToByte(g);
                soft[index + 2] = ToByte(r);
                soft[index + 3] = 255;
            }
        }

        var recipe = GlyphMaterialRecipe.None;
        foreach (var slot in _slots)
        {
            if (slot.Glass)
            {
                recipe = slot.Recipe;
                break;
            }
        }

        // The desktop blur model: DWM host backdrop baseline plus the recipe's
        // Win2D Gaussian supplement, in quadrature.
        BlurSoftBackdrop(GlassBlurSigma(recipe));
    }

    /// <summary>
    /// Stage blur σ in virtual pixels for a recipe: the DWM host-backdrop
    /// baseline (σ ≈ 30 px) combined in quadrature with the recipe's Win2D
    /// Gaussian supplement. With the recipe's blur alone the acrylic/frosted
    /// ratio would be exaggerated (3 vs 18 DIP); on the desktop both sit on the
    /// same σ30 backdrop, so sqrt(900 + 9) vs sqrt(900 + 324) is the credible
    /// ratio this model reproduces.
    /// </summary>
    internal static double GlassBlurSigma(GlyphMaterialRecipe recipe)
    {
        var supplement = GlassEffectParameters.FromRecipe(recipe).BlurAmount;
        return Math.Sqrt(
            DwmBackdropBlurSigma * DwmBackdropBlurSigma + supplement * supplement);
    }

    /// <summary>
    /// Approximates a Gaussian of <paramref name="sigmaStage"/> virtual pixels
    /// on the quarter-resolution blurred backdrop with three box-blur passes
    /// (replicated borders). The three box widths are chosen so their combined
    /// variance matches sigma², and every pass is a sliding-window running sum,
    /// so the cost is O(1) per pixel regardless of sigma: the σ30 baseline is
    /// as cheap as the old 2 px base. Runs on at most 320x180 pixels.
    /// </summary>
    private void BlurSoftBackdrop(double sigmaStage)
    {
        var sigma = sigmaStage / SoftBackdropScale;
        if (!(sigma >= 0.5))
        {
            // Below half a soft-grid pixel the quarter-resolution sample
            // already is the blurred backdrop.
            return;
        }

        var source = _softBackdrop!;
        var pixels = SoftWidth * SoftHeight;
        _softScratch ??= new float[pixels * 3];
        _softScratch2 ??= new float[pixels * 3];
        var a = _softScratch;
        var b = _softScratch2;

        // Bytes -> float RGB working buffer (BGRA source order is B, G, R).
        for (var i = 0; i < pixels; i++)
        {
            a[i * 3] = source[i * 4];
            a[i * 3 + 1] = source[i * 4 + 1];
            a[i * 3 + 2] = source[i * 4 + 2];
        }

        Span<int> boxes = stackalloc int[3];
        BoxWidths(sigma, boxes);
        foreach (var width in boxes)
        {
            var radius = width / 2;
            if (radius <= 0)
            {
                continue;
            }

            BoxBlurHorizontal(a, b, radius);
            BoxBlurVertical(b, a, radius);
        }

        // Float RGB -> opaque bytes.
        for (var i = 0; i < pixels; i++)
        {
            source[i * 4] = (byte)Math.Clamp((int)Math.Round(a[i * 3]), 0, 255);
            source[i * 4 + 1] = (byte)Math.Clamp((int)Math.Round(a[i * 3 + 1]), 0, 255);
            source[i * 4 + 2] = (byte)Math.Clamp((int)Math.Round(a[i * 3 + 2]), 0, 255);
            source[i * 4 + 3] = 255;
        }
    }

    /// <summary>
    /// Three odd box widths whose combined variance matches
    /// <paramref name="sigma"/>² (the classic three-box Gaussian
    /// approximation: var(box of width w) = (w² − 1) / 12).
    /// </summary>
    private static void BoxWidths(double sigma, Span<int> widths)
    {
        const int Count = 3;
        var ideal = Math.Sqrt((12 * sigma * sigma / Count) + 1);
        var lower = (int)Math.Floor(ideal);
        if (lower % 2 == 0)
        {
            lower--;
        }

        if (lower < 1)
        {
            lower = 1;
        }

        var upper = lower + 2;
        var idealCount = (12 * sigma * sigma - Count * lower * lower - 4 * Count * lower - 3 * Count)
                         / (-4.0 * lower - 4);
        var lowerCount = (int)Math.Round(idealCount);
        for (var i = 0; i < Count; i++)
        {
            widths[i] = i < lowerCount ? lower : upper;
        }
    }

    /// <summary>Horizontal sliding-window box blur (replicated borders), float RGB.</summary>
    private static void BoxBlurHorizontal(float[] source, float[] destination, int radius)
    {
        var window = 2 * radius + 1;
        var inverse = 1f / window;
        for (var y = 0; y < SoftHeight; y++)
        {
            var row = y * SoftWidth;
            for (var c = 0; c < 3; c++)
            {
                var sum = 0f;
                for (var k = -radius; k <= radius; k++)
                {
                    sum += source[(row + Math.Clamp(k, 0, SoftWidth - 1)) * 3 + c];
                }

                for (var x = 0; x < SoftWidth; x++)
                {
                    destination[(row + x) * 3 + c] = sum * inverse;
                    var add = Math.Clamp(x + radius + 1, 0, SoftWidth - 1);
                    var remove = Math.Clamp(x - radius, 0, SoftWidth - 1);
                    sum += source[(row + add) * 3 + c] - source[(row + remove) * 3 + c];
                }
            }
        }
    }

    /// <summary>Vertical sliding-window box blur (replicated borders), float RGB.</summary>
    private static void BoxBlurVertical(float[] source, float[] destination, int radius)
    {
        var window = 2 * radius + 1;
        var inverse = 1f / window;
        for (var x = 0; x < SoftWidth; x++)
        {
            for (var c = 0; c < 3; c++)
            {
                var sum = 0f;
                for (var k = -radius; k <= radius; k++)
                {
                    sum += source[(Math.Clamp(k, 0, SoftHeight - 1) * SoftWidth + x) * 3 + c];
                }

                for (var y = 0; y < SoftHeight; y++)
                {
                    destination[(y * SoftWidth + x) * 3 + c] = sum * inverse;
                    var add = Math.Clamp(y + radius + 1, 0, SoftHeight - 1);
                    var remove = Math.Clamp(y - radius, 0, SoftHeight - 1);
                    sum += source[(add * SoftWidth + x) * 3 + c] - source[(remove * SoftWidth + x) * 3 + c];
                }
            }
        }
    }

    /// <summary>
    /// Copies the sharp synthetic backdrop into a stage pixel rectangle
    /// (clipped to the virtual stage), nearest-upscaling the half-resolution
    /// cache 2x. Pixels are opaque premultiplied BGRA.
    /// </summary>
    private void FillSharpBackdrop(byte[] stage, int left, int top, int right, int bottom)
    {
        var sharp = _sharpBackdrop!;
        var x0 = Math.Clamp(left, 0, VirtualWidth);
        var x1 = Math.Clamp(right, 0, VirtualWidth);
        var y0 = Math.Clamp(top, 0, VirtualHeight);
        var y1 = Math.Clamp(bottom, 0, VirtualHeight);
        if (x1 <= x0 || y1 <= y0)
        {
            return;
        }

        for (var y = y0; y < y1; y++)
        {
            var sourceRow = (y / SharpBackdropScale) * SharpWidth * 4;
            var destinationRow = y * VirtualWidth * 4;
            for (var x = x0; x < x1; x++)
            {
                var source = sourceRow + (x / SharpBackdropScale) * 4;
                var destination = destinationRow + x * 4;
                stage[destination] = sharp[source];
                stage[destination + 1] = sharp[source + 1];
                stage[destination + 2] = sharp[source + 2];
                stage[destination + 3] = 255;
            }
        }
    }

    /// <summary>
    /// Composites one glass slot over the synthetic backdrop: the neutral glass
    /// fill (the blurred backdrop run through the same luminosity lift and
    /// matte transfer as the desktop fill graph) masked by the fill coverage,
    /// the shell overlay (tint, haze, clear-coat, edge refraction, dispersion,
    /// grain, outer stroke and glow) on top, and the result laid over the
    /// opaque stage pixel. Pixels with neither mask nor overlay alpha leave the
    /// backdrop untouched. Returns the clipped stage rectangle the slot covers.
    /// </summary>
    private PixelRect? CompositeGlass(
        byte[] stage,
        Slot slot,
        ReadOnlySpan<byte> overlay,
        ReadOnlySpan<byte> mask,
        int left,
        int top)
    {
        var width = slot.Width;
        var height = slot.Height;
        var x0 = Math.Max(0, left);
        var y0 = Math.Max(0, top);
        var x1 = Math.Min(VirtualWidth, left + width);
        var y1 = Math.Min(VirtualHeight, top + height);
        if (x1 <= x0 || y1 <= y0)
        {
            return null;
        }

        // The recipe → effect mapping is the same one the real glass presenter
        // feeds into its Win2D GaussianBlur + ColorMatrix graph, applied
        // through the one shared GlassFillTransfer so the stage fill and the
        // desktop ColorMatrix can never drift apart.
        var transfer = GlassEffectParameters.FromRecipe(slot.Recipe).CreateTransfer();
        var soft = _softBackdrop!;

        for (var y = y0; y < y1; y++)
        {
            var localY = y - top;
            var maskRow = localY * width * 4;
            var stageRow = y * VirtualWidth * 4;
            for (var x = x0; x < x1; x++)
            {
                var localX = x - left;
                var index = maskRow + localX * 4;
                var maskAlpha = mask[index + 3];
                var overlayAlpha = overlay[index + 3];
                if (maskAlpha == 0 && overlayAlpha == 0)
                {
                    continue;
                }

                // Shell overlay (outer stroke, glow, tint, haze, clear-coat,
                // edge refraction/dispersion, grain) sits above the glass fill.
                double outB = 0;
                double outG = 0;
                double outR = 0;
                double outA = 0;
                if (overlayAlpha > 0)
                {
                    outA = overlayAlpha / 255.0;
                    outB = overlay[index] / 255.0;
                    outG = overlay[index + 1] / 255.0;
                    outR = overlay[index + 2] / 255.0;
                }

                if (maskAlpha > 0)
                {
                    SampleSoftBackdrop(soft, x, y, out var bgR, out var bgG, out var bgB);

                    // Neutral fill transfer, identical to the desktop fill
                    // ColorMatrix: desaturate, compress contrast toward mid
                    // grey (matte), then lift toward white (luminosity).
                    var (fr, fg, fb) = transfer.Apply((float)bgR, (float)bgG, (float)bgB);
                    var r = (double)fr;
                    var g = (double)fg;
                    var b = (double)fb;

                    // Glass fill under the overlay: overlay + glass * (1 - overlayAlpha).
                    var glassAlpha = maskAlpha / 255.0;
                    var remain = 1 - outA;
                    outB += b * glassAlpha * remain;
                    outG += g * glassAlpha * remain;
                    outR += r * glassAlpha * remain;
                    outA += glassAlpha * remain;
                }

                // Source-over the result on the (opaque) stage backdrop.
                var destination = stageRow + x * 4;
                var inverse = 1 - outA;
                var destinationA = stage[destination + 3] / 255.0;
                var finalA = outA + destinationA * inverse;
                stage[destination] = ToByte(Math.Clamp(outB + stage[destination] / 255.0 * inverse, 0, finalA));
                stage[destination + 1] = ToByte(Math.Clamp(outG + stage[destination + 1] / 255.0 * inverse, 0, finalA));
                stage[destination + 2] = ToByte(Math.Clamp(outR + stage[destination + 2] / 255.0 * inverse, 0, finalA));
                stage[destination + 3] = ToByte(finalA);
            }
        }

        return new PixelRect(x0, y0, x1 - x0, y1 - y0);
    }

    /// <summary>Bilinear sample of the quarter-resolution blurred backdrop at a stage pixel.</summary>
    private static void SampleSoftBackdrop(byte[] soft, int stageX, int stageY, out double r, out double g, out double b)
    {
        var u = (stageX + 0.5) / SoftBackdropScale - 0.5;
        var v = (stageY + 0.5) / SoftBackdropScale - 0.5;
        var x0 = (int)Math.Floor(u);
        var y0 = (int)Math.Floor(v);
        var tx = u - x0;
        var ty = v - y0;
        var ix0 = Math.Clamp(x0, 0, SoftWidth - 1);
        var ix1 = Math.Clamp(x0 + 1, 0, SoftWidth - 1);
        var iy0 = Math.Clamp(y0, 0, SoftHeight - 1);
        var iy1 = Math.Clamp(y0 + 1, 0, SoftHeight - 1);
        var i00 = (iy0 * SoftWidth + ix0) * 4;
        var i10 = (iy0 * SoftWidth + ix1) * 4;
        var i01 = (iy1 * SoftWidth + ix0) * 4;
        var i11 = (iy1 * SoftWidth + ix1) * 4;
        var w00 = (1 - tx) * (1 - ty);
        var w10 = tx * (1 - ty);
        var w01 = (1 - tx) * ty;
        var w11 = tx * ty;
        b = (soft[i00] * w00 + soft[i10] * w10 + soft[i01] * w01 + soft[i11] * w11) / 255.0;
        g = (soft[i00 + 1] * w00 + soft[i10 + 1] * w10 + soft[i01 + 1] * w01 + soft[i11 + 1] * w11) / 255.0;
        r = (soft[i00 + 2] * w00 + soft[i10 + 2] * w10 + soft[i01 + 2] * w01 + soft[i11 + 2] * w11) / 255.0;
    }

    /// <summary>The stage pixel rectangle a slot covers, clipped to the virtual stage.</summary>
    private static (int Left, int Top, int Right, int Bottom) SlotStageRect(Slot slot)
    {
        var left = (int)Math.Round(slot.Anchor.X);
        var top = (int)Math.Round(slot.Anchor.Y);
        return (
            Math.Clamp(left, 0, VirtualWidth),
            Math.Clamp(top, 0, VirtualHeight),
            Math.Clamp(left + slot.Width, 0, VirtualWidth),
            Math.Clamp(top + slot.Height, 0, VirtualHeight));
    }

    private static byte ToByte(double value) => (byte)Math.Clamp((int)Math.Round(value * 255.0), 0, 255);

    private Slot? SelectMostChangedSlot()
    {
        Slot? best = null;
        var bestDelta = int.MinValue;
        foreach (var slot in _slots)
        {
            var delta = slot.Timeline.FrameVersion - slot.LastRenderedVersion;
            if (slot.ParallaxVersion != slot.LastComposedParallaxVersion)
            {
                delta += 1;
            }

            if (delta <= 0 && (slot.Timeline.HasActiveFrame || slot.Parallax.NeedsFrame))
            {
                delta = 1;
            }

            if (delta > bestDelta)
            {
                bestDelta = delta;
                best = slot;
            }
        }

        return best;
    }

    private static void ClearBounds(byte[] stage, PixelRect bounds)
    {
        var x0 = Math.Clamp((int)bounds.X, 0, VirtualWidth);
        var y0 = Math.Clamp((int)bounds.Y, 0, VirtualHeight);
        var x1 = Math.Clamp((int)(bounds.X + bounds.Width), 0, VirtualWidth);
        var y1 = Math.Clamp((int)(bounds.Y + bounds.Height), 0, VirtualHeight);
        if (x1 <= x0 || y1 <= y0)
        {
            return;
        }

        for (var y = y0; y < y1; y++)
        {
            Array.Clear(stage, y * VirtualWidth * 4 + x0 * 4, (x1 - x0) * 4);
        }
    }

    private static PixelRect? Composite(
        byte[] stage,
        ReadOnlySpan<byte> source,
        int width,
        int height,
        int left,
        int top)
    {
        var x0 = Math.Max(0, left);
        var y0 = Math.Max(0, top);
        var x1 = Math.Min(VirtualWidth, left + width);
        var y1 = Math.Min(VirtualHeight, top + height);
        if (x1 <= x0 || y1 <= y0)
        {
            return null;
        }

        for (var y = y0; y < y1; y++)
        {
            var sourceRow = (y - top) * width * 4;
            var destinationRow = y * VirtualWidth * 4;
            for (var x = x0; x < x1; x++)
            {
                var sourceIndex = sourceRow + (x - left) * 4;
                var alpha = source[sourceIndex + 3];
                if (alpha == 0)
                {
                    continue;
                }

                var destinationIndex = destinationRow + x * 4;
                if (alpha == 255)
                {
                    stage[destinationIndex] = source[sourceIndex];
                    stage[destinationIndex + 1] = source[sourceIndex + 1];
                    stage[destinationIndex + 2] = source[sourceIndex + 2];
                    stage[destinationIndex + 3] = 255;
                    continue;
                }

                var inverse = 255 - alpha;
                var destinationAlpha = alpha + stage[destinationIndex + 3] * inverse / 255;
                if (destinationAlpha > 255)
                {
                    destinationAlpha = 255;
                }

                stage[destinationIndex] = CompositeChannel(
                    source[sourceIndex],
                    stage[destinationIndex],
                    inverse,
                    destinationAlpha);
                stage[destinationIndex + 1] = CompositeChannel(
                    source[sourceIndex + 1],
                    stage[destinationIndex + 1],
                    inverse,
                    destinationAlpha);
                stage[destinationIndex + 2] = CompositeChannel(
                    source[sourceIndex + 2],
                    stage[destinationIndex + 2],
                    inverse,
                    destinationAlpha);
                stage[destinationIndex + 3] = (byte)destinationAlpha;
            }
        }

        return new PixelRect(x0, y0, x1 - x0, y1 - y0);
    }

    private static byte CompositeChannel(byte source, byte destination, int inverseAlpha, int alpha)
    {
        var value = source + destination * inverseAlpha / 255;
        return (byte)Math.Min(value, alpha);
    }

    private enum SlotState
    {
        PendingStart,
        Popping,
        Holding,
        Exiting,
    }

    private sealed class Slot
    {
        public int SampleIndex { get; set; }

        public LyricLine Line { get; set; } = null!;

        public LineLayoutPlan Plan { get; set; } = null!;

        /// <summary>True when the slot was laid out for the glass preview.</summary>
        public bool Glass { get; set; }

        /// <summary>Resolved material recipe of the glass preview.</summary>
        public GlyphMaterialRecipe Recipe { get; set; } = GlyphMaterialRecipe.None;

        public LineCompositor Compositor { get; set; } = null!;

        public LineAnimationTimeline Timeline { get; set; } = null!;

        public ParallaxMotion Parallax { get; set; } = null!;

        public int Width { get; set; }

        public int Height { get; set; }

        public int OffsetX { get; set; }

        public int OffsetY { get; set; }

        public double StyleOpacity { get; set; }

        public PixelRect Anchor { get; set; }

        public int NextUnitIndex { get; set; }

        public TimeSpan NextUnitAt { get; set; }

        public TimeSpan HoldUntil { get; set; }

        public SlotState State { get; set; }

        public TimeSpan? StartedAt { get; set; }

        public TimeSpan? ExitStartedAt { get; set; }

        public ExitEffect? ExitEffect { get; set; }

        public int LastRenderedVersion { get; set; }

        /// <summary>Bumped every time <see cref="Parallax"/> publishes a new pose.</summary>
        public int ParallaxVersion { get; set; }

        /// <summary>Parallax version the last composite of this slot used.</summary>
        public int LastComposedParallaxVersion { get; set; }

        public LineSample? LastSample { get; set; }

        public PixelRect? LastCompositeBounds { get; set; }
    }

    private readonly record struct SlotPlaybackState(
        int SampleIndex,
        int NextUnitIndex,
        TimeSpan? StartedAt,
        SlotState State,
        TimeSpan? ExitStartedAt,
        ExitEffect? ExitEffect);
}
