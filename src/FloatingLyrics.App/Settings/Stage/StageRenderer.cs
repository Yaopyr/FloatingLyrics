using System.Buffers;
using System.Globalization;
using System.Threading;
using System.Windows;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Placement;

namespace FloatingLyrics.App.Settings.Stage;

/// <summary>
/// Renders the settings stage: a virtual 1280x720 screen composited with the
/// same <see cref="LineCompositor"/> the desktop overlay uses, then scaled into
/// the caller's <c>WriteableBitmap</c> back buffer. The stage owns a separate
/// 4 MB <see cref="GlyphBitmapCache"/> and never touches <see cref="OverlayManager"/>,
/// its frame clock or its surfaces. An idle frame (no active animation, no due
/// transition) returns false without writing a single byte, which is what keeps
/// the 30 fps timer cheap while the settings window is open.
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

    private static readonly PixelRect VirtualWorkArea = new(0, 0, VirtualWidth, VirtualHeight);
    private static readonly TimeSpan UnitInterval = TimeSpan.FromMilliseconds(LinePreparation.PreviewUnitIntervalMs);

    private static int _dustSkipLogged;

    private readonly int _pixelWidth;
    private readonly int _pixelHeight;
    private readonly GlyphBitmapCache _cache = new(GlyphCacheBudget);
    private readonly TextMeasurer _measurer = new();
    private readonly Action<string> _logInfo;
    private readonly List<Slot> _slots = [];

    private AppConfig _config = AppConfig.CreateDefault();
    private Random _random = CreateRandom();
    private byte[]? _stage = new byte[VirtualWidth * VirtualHeight * 4];
    private byte[] _scratch = [];
    private bool _disposed;

    internal StageRenderer(int pixelWidth, int pixelHeight, Action<string>? logInfo = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelWidth, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelHeight, 1);

        _pixelWidth = pixelWidth;
        _pixelHeight = pixelHeight;
        _logInfo = logInfo ?? (message => AppLog.Info(message));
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

    /// <summary>
    /// True while at least one line still animates or has not been presented
    /// since its last mutation. Does not account for due scheduled transitions,
    /// which <see cref="RenderFrame"/> also checks.
    /// </summary>
    internal bool NeedsFrame =>
        _slots.Any(slot =>
            slot.Timeline.HasActiveFrame || slot.Timeline.FrameVersion != slot.LastRenderedVersion);

    /// <summary>
    /// Rebuilds every slot for the current configuration, one slot per
    /// <see cref="LayoutConfig.MaxVisibleLines"/> (up to five), cycling the three
    /// samples. The random stream restarts from the fixed seed, so the same
    /// configuration always lays the stage out identically.
    /// </summary>
    internal void Rebuild(AppConfig config)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(config);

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

        if (!NeedsRender(now))
        {
            return false;
        }

        var stage = _stage ?? throw new ObjectDisposedException(nameof(StageRenderer));

        foreach (var slot in _slots)
        {
            Advance(slot, now);
        }

        foreach (var slot in _slots)
        {
            slot.LastSample = slot.Timeline.Sample(now, deltaSeconds);
        }

        ComposeStage(stage);
        ScaleBilinear(
            stage,
            VirtualWidth,
            VirtualHeight,
            target,
            _pixelWidth,
            _pixelHeight,
            stride);

        foreach (var slot in _slots)
        {
            slot.LastRenderedVersion = slot.Timeline.FrameVersion;
        }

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

        // Drop the ~3.6 MB virtual screen now instead of waiting for the finalizer
        // or the next GC; the settings window may stay closed for a long time.
        _stage = null;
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
        var plan = LinePreparation.Plan(
            line,
            slot.SampleIndex,
            config,
            dpiScale: 1.0,
            VirtualWorkArea,
            _cache,
            _measurer,
            _random,
            motionAllowed);
        var size = LinePreparation.SurfaceSize(plan.Plan, dpiScale: 1.0);

        slot.Line = line;
        slot.Plan = plan.Plan;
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
            MusicReactiveOptions.Disabled);
        slot.Anchor = Place(slot, config);
        slot.LastRenderedVersion = -1;
        slot.LastSample = null;
        slot.State = SlotState.PendingStart;
        slot.NextUnitIndex = 0;
        slot.NextUnitAt = TimeSpan.MinValue;
        slot.HoldUntil = TimeSpan.MaxValue;

        EnsureScratch(slot.Width, slot.Height);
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
    }

    private bool NeedsRender(TimeSpan now)
    {
        foreach (var slot in _slots)
        {
            if (slot.State == SlotState.PendingStart
                || slot.Timeline.HasActiveFrame
                || slot.Timeline.FrameVersion != slot.LastRenderedVersion
                || HasDueEvent(slot, now))
            {
                return true;
            }
        }

        return false;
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

        slot.Timeline.BeginExit(PickExitEffect(), fadeMs, now);
        slot.State = SlotState.Exiting;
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

    private void ComposeStage(byte[] stage)
    {
        Array.Clear(stage);

        foreach (var slot in _slots)
        {
            if (slot.LastSample is null)
            {
                continue;
            }

            var length = slot.Width * slot.Height * 4;
            var line = _scratch.AsSpan(0, length);
            slot.Compositor.Render(
                line,
                slot.Width * 4,
                slot.Plan,
                slot.LastSample,
                dpiScale: 1.0,
                surfaceOpacity: slot.StyleOpacity,
                offsetX: slot.OffsetX,
                offsetY: slot.OffsetY);
            Composite(
                stage,
                line,
                slot.Width,
                slot.Height,
                (int)Math.Round(slot.Anchor.X),
                (int)Math.Round(slot.Anchor.Y));
        }
    }

    private void Composite(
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
            return;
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

        public LineCompositor Compositor { get; set; } = null!;

        public LineAnimationTimeline Timeline { get; set; } = null!;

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

        public int LastRenderedVersion { get; set; }

        public LineSample? LastSample { get; set; }
    }
}
