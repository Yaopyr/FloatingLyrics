using FloatingLyrics.App.Overlay;
using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// Pure time function for one lyric line: the per-glyph pops, the ambient
/// float/shake drift, the translation fade and the six exit effects, all
/// sampled per frame by the software compositor. The seed feeds every random
/// value so playback is deterministic.
/// </summary>
public sealed class LineAnimationTimeline
{
    private const double BaseDurationMs = 420;
    private const double MinFlyDistance = 40;
    private const double MaxFlyDistance = 120;
    private const double TranslationDurationMs = 300;
    private const double FloatRotationAmplitude = 0.6;
    private const double MinFloatPeriodSeconds = 6;
    private const double MaxFloatPeriodSeconds = 12;
    private const double MinShakePeriodMs = 90;
    private const double MaxShakePeriodMs = 180;

    // A UI-thread stall must not jump the sine phases, so a single step is
    // capped exactly like the former DispatcherTimer loop.
    private const double MaxMotionStepSeconds = 0.06;

    // The dust loop is hard-capped at 2.1 s; the particles themselves are
    // owned by the compositor, this timeline only marks the start.
    private const double DustMaxSeconds = 2.1;

    // Music energy is integrated over the same per-frame step as the ambient
    // motion, so the pulse never jumps after a UI stall.
    private const double MaxMusicStepSeconds = 0.06;

    private readonly LineLayoutPlan _plan;
    private readonly AnimationSettings _settings;
    private readonly bool _motionAllowed;
    private readonly Random _random;
    private readonly double _textureScale;
    private readonly int _glyphCount;
    private readonly GlyphState[] _glyphs;
    private readonly GlyphFrame[] _frames;
    private readonly LineSample _sample;
    private readonly Dictionary<int, int> _glyphIndexByUnit = [];
    private readonly double _popDurationMs;
    private readonly IMusicEnergySource? _musicEnergy;
    private readonly MusicReactiveOptions _musicReactive;

    private double _linePulse;
    private double _fallbackPulse;
    private double _previewBeatClock;

    private bool _motionControllable;
    private bool _motionEnabled;
    private double _motionTime;
    private double _floatAmplitude;
    private double _shakeAmplitude;
    private MotionMode _motionMode;
    private bool _hasFloat;
    private bool _hasShake;
    private double _floatPeriod = 1;
    private double _floatPhaseX;
    private double _floatPhaseY;
    private double _floatPhaseRotate;
    private double _shakePeriod = 0.1;
    private double[] _shakePhaseX = [];
    private double[] _shakePhaseY = [];
    private double _lineShakePhaseX;
    private double _lineShakePhaseY;
    private double[] _glyphFloatPeriod = [];
    private double[] _glyphFloatPhaseX = [];
    private double[] _glyphFloatPhaseY = [];

    private double[] _glyphMotionX = [];
    private double[] _glyphMotionY = [];
    private double _lineMotionX;
    private double _lineMotionY;
    private double _lineMotionRotation;

    private TimeSpan? _translationStart;
    private ExitState? _exit;

    public LineAnimationTimeline(
        LineLayoutPlan plan,
        AnimationSettings settings,
        bool motionAllowed,
        int seed,
        IMusicEnergySource? musicEnergy = null,
        MusicReactiveOptions musicReactive = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(settings);

        _plan = plan;
        _settings = settings;
        _motionAllowed = motionAllowed;
        _musicEnergy = musicEnergy;
        _musicReactive = musicReactive;
        _random = new Random(seed);
        _textureScale = plan.TextureScale;
        _glyphCount = plan.Glyphs.Count;
        _glyphs = new GlyphState[_glyphCount];
        for (var i = 0; i < _glyphCount; i++)
        {
            _glyphs[i] = new GlyphState();
            _glyphIndexByUnit[plan.Glyphs[i].UnitIndex] = i;
        }

        var speed = Math.Clamp(settings.Speed, 0.3, 2.0);
        _popDurationMs = BaseDurationMs / speed;

        // The glyph count never changes, so the frame array and the sample it
        // fills are allocated once and rewritten on every sample.
        _frames = new GlyphFrame[_glyphCount];
        _sample = new LineSample(_frames);

        if (motionAllowed)
        {
            BuildMotion();
        }
    }

    /// <summary>
    /// Increments whenever a mutation can change the sampled output, so the
    /// manager can skip compositing a frame whose inputs did not change.
    /// <see cref="Sample"/> itself never changes it.
    /// </summary>
    public int FrameVersion { get; private set; }

    /// <summary>
    /// True while sampling can still change the picture: an animated pop, the
    /// translation fade, an exit or the ambient float/shake is still running.
    /// Set by the mutators and recomputed at the end of every
    /// <see cref="Sample"/>.
    /// </summary>
    public bool HasActiveFrame { get; private set; }

    /// <summary>
    /// Starts the pop animation of one glyph the first time it is called. A
    /// repeated call for a glyph that already has a state is a no-op (animated
    /// or static), so a seek that replays the line does not restart or
    /// re-animate the visible glyphs.
    /// </summary>
    public void Pop(int unitIndex, bool animate, TimeSpan now)
    {
        if (!_glyphIndexByUnit.TryGetValue(unitIndex, out var index))
        {
            return;
        }

        var state = _glyphs[index];
        if (state.Pop is not null)
        {
            return;
        }

        if (!animate)
        {
            state.Pop = new PopAnimation(PopKind.Fade, false, now, 0, 0, 0, 0);
            FrameVersion++;
            HasActiveFrame = true;
            return;
        }

        // The glyph keeps the scale captured when it pops: the energy read here
        // is the punch that accompanied the character, so a quieter follow-up
        // frame does not shrink it again.
        if (_musicReactive.Enabled)
        {
            var snapshot = _musicEnergy?.Read() ?? MusicEnergySnapshot.Unavailable;
            if (snapshot.IsAudioAvailable)
            {
                var energy = MusicReactiveMapping.GlyphEnergy(snapshot.Level, snapshot.Punch);
                state.EnergyScale = MusicReactiveMapping.GlyphScaleFactor(
                    energy,
                    _musicReactive.Intensity);
            }
            else
            {
                state.EnergyScale = 1;
                if (!_musicReactive.SyntheticPreview)
                {
                    _fallbackPulse = 1;
                }
            }
        }

        var options = new List<PopKind>(4);
        if (_settings.Elastic)
        {
            options.Add(PopKind.Elastic);
        }

        if (_settings.Rotate)
        {
            options.Add(PopKind.Rotate);
        }

        if (_settings.FlyIn)
        {
            options.Add(PopKind.FlyIn);
        }

        options.Add(PopKind.Fade);

        var kind = options[_random.Next(options.Count)];
        var rotationFrom = 0.0;
        var flyX = 0.0;
        var flyY = 0.0;
        switch (kind)
        {
            case PopKind.Rotate:
                rotationFrom = _random.Next(2) == 0 ? -120 : 120;
                break;
            case PopKind.FlyIn:
            {
                var angle = _random.NextDouble() * Math.PI * 2;
                var distance = (MinFlyDistance + _random.NextDouble() * (MaxFlyDistance - MinFlyDistance))
                    * _textureScale;
                flyX = Math.Cos(angle) * distance;
                flyY = Math.Sin(angle) * distance;
                break;
            }
        }

        state.Pop = new PopAnimation(
            kind,
            true,
            now,
            _popDurationMs,
            rotationFrom,
            flyX,
            flyY);
        FrameVersion++;
        HasActiveFrame = true;
    }

    /// <summary>Starts the 300 ms translation fade-in.</summary>
    public void ShowTranslation(TimeSpan now)
    {
        if (_plan.Translation is null)
        {
            return;
        }

        _translationStart = now;
        FrameVersion++;
        HasActiveFrame = true;
    }

    /// <summary>
    /// Freezes or resumes the ambient float/shake. The clock is paused rather
    /// than reset, so resuming never snaps the glyphs back to rest.
    /// </summary>
    public void SetMotionEnabled(bool enabled)
    {
        if (!_motionControllable || _motionEnabled == enabled)
        {
            return;
        }

        _motionEnabled = enabled;
        FrameVersion++;
        HasActiveFrame = true;
    }

    /// <summary>
    /// Starts one exit effect. Fade, scatter, reverse, float-up and shrink stop
    /// the ambient motion first; dust keeps it running so the line keeps
    /// drifting while it crumbles.
    /// </summary>
    public void BeginExit(ExitEffect effect, int durationMs, TimeSpan now)
    {
        // Every exit freezes the ambient float/shake except dust, which keeps
        // drifting while the particles crumble (matching the old behavior).
        if (effect != ExitEffect.Dust)
        {
            SetMotionEnabled(false);
        }

        var glyphExits = new GlyphExit[_glyphCount];
        var endMs = 0.0;
        var lineDurationMs = 0.0;
        double? translationFadeMs = null;

        switch (effect)
        {
            case ExitEffect.Fade:
                endMs = Math.Max(0, durationMs);
                lineDurationMs = endMs;
                break;

            case ExitEffect.FloatUp:
            case ExitEffect.Shrink:
                lineDurationMs = Math.Max(100, durationMs);
                endMs = lineDurationMs;
                break;

            case ExitEffect.Scatter:
            {
                var ms = Math.Max(100, durationMs);
                lineDurationMs = ms;
                translationFadeMs = ms;
                var total = (double)ms;
                for (var i = 0; i < _glyphCount; i++)
                {
                    var delay = _random.Next(0, 81);
                    var dx = NextRandomUnit() * 55 * _textureScale;
                    var dy = NextRandomUnit() * 40 * _textureScale;
                    var targetAngle = NextRandomUnit() * 30;
                    glyphExits[i] = new GlyphExit(dx, dy, 0.55, targetAngle, delay, ms, ms);
                    total = Math.Max(total, delay + ms);
                }

                endMs = total + 40;
                break;
            }

            case ExitEffect.ReversePerCharacter:
            {
                var ms = Math.Max(100, durationMs);
                var opacityMs = Math.Max(100, ms / 2);
                var step = Math.Max(20, ms / Math.Max(2, _glyphCount * 2));
                lineDurationMs = ms;
                translationFadeMs = ms;
                var total = (double)ms;
                for (var i = 0; i < _glyphCount; i++)
                {
                    var delay = (_glyphCount - 1 - i) * step;
                    glyphExits[i] = new GlyphExit(
                        0,
                        -8 * _textureScale,
                        0.7,
                        0,
                        delay,
                        ms,
                        opacityMs);
                    total = Math.Max(total, delay + opacityMs);
                }

                endMs = total + 40;
                break;
            }

            case ExitEffect.Dust:
                // Task 7's DustExit owns the real completion time (min 2.1 s,
                // particle maxEnd); dust makes the line invisible immediately,
                // matching the old code collapsing the line's children.
                endMs = DustMaxSeconds * 1000;
                break;
        }

        _exit = new ExitState(effect, now, endMs, lineDurationMs, glyphExits, translationFadeMs);
        FrameVersion++;
        HasActiveFrame = true;
    }

    /// <summary>True once the exit's total (including stagger) has elapsed.</summary>
    public bool ExitCompleted(TimeSpan now) =>
        _exit is not null && (now - _exit.Start).TotalMilliseconds >= _exit.EndMs;

    /// <summary>
    /// Samples the line at <paramref name="now"/> and advances the ambient
    /// motion by <paramref name="deltaSeconds"/> (capped at 60 ms).
    /// </summary>
    public LineSample Sample(TimeSpan now, double deltaSeconds)
    {
        AdvanceMotion(deltaSeconds);
        ComputeMotion();

        for (var i = 0; i < _glyphCount; i++)
        {
            var resting = _plan.Glyphs[i].RestingRotation;
            var frame = EvaluatePop(_glyphs[i].Pop, now, resting);
            frame = frame with { Scale = frame.Scale * _glyphs[i].EnergyScale };

            if (_motionMode == MotionMode.PerCharacter)
            {
                frame = frame with
                {
                    OffsetX = frame.OffsetX + _glyphMotionX[i],
                    OffsetY = frame.OffsetY + _glyphMotionY[i],
                };
            }

            frame = ApplyGlyphExit(frame, i, now);
            _frames[i] = frame with { Visible = frame.Visible && frame.Opacity > 0 };
        }

        var lineOpacity = EvaluateLineOpacity(now);
        var lineScale = 1.0;
        var lineOffsetY = _lineMotionY;
        var lineOffsetX = _lineMotionX;
        var lineRotation = _lineMotionRotation;

        if (_exit is not null)
        {
            if (_exit.Effect == ExitEffect.FloatUp)
            {
                var eased = WpfEasing.QuadraticOut(Progress(ElapsedMs(now), _exit.LineDurationMs));
                lineOffsetY += -48 * _textureScale * eased;
            }
            else if (_exit.Effect == ExitEffect.Shrink)
            {
                var eased = WpfEasing.QuadraticOut(Progress(ElapsedMs(now), _exit.LineDurationMs));
                lineScale = 1 - 0.85 * eased;
            }
        }

        lineScale *= EvaluateMusicScale(deltaSeconds);

        _sample.LineOffsetX = lineOffsetX;
        _sample.LineOffsetY = lineOffsetY;
        _sample.LineRotation = lineRotation;
        _sample.LineScale = lineScale;
        _sample.Opacity = lineOpacity;
        _sample.TranslationOpacity = EvaluateTranslation(now);
        HasActiveFrame = ComputeActiveFrame(now);
        return _sample;
    }

    /// <summary>
    /// True while the next sample can still differ: ambient motion is running,
    /// an animated pop has not finished, the translation is still fading in or
    /// an exit has not completed.
    /// </summary>
    private bool ComputeActiveFrame(TimeSpan now)
    {
        // A live energy source keeps changing the line scale every frame, so the
        // compositor must keep sampling even when the classic animations idle.
        if (_musicReactive.Enabled && _glyphCount > 0)
        {
            return true;
        }

        // An empty line has nothing ambient to animate; letting motion keep
        // reporting would hold the 16 ms clock alive with no visible change.
        if (_glyphCount > 0 && _motionControllable && _motionEnabled)
        {
            return true;
        }

        for (var i = 0; i < _glyphCount; i++)
        {
            if (_glyphs[i].Pop is { Animate: true } pop
                && (now - pop.Start).TotalMilliseconds < pop.DurationMs)
            {
                return true;
            }
        }

        if (_translationStart is { } start
            && (now - start).TotalMilliseconds < TranslationDurationMs)
        {
            return true;
        }

        return _exit is not null && !ExitCompleted(now);
    }

    /// <summary>
    /// The whole-line scale factor driven by music energy: the live pulse when
    /// audio is available, otherwise the pop fallback pulse, or a periodic
    /// synthetic preview pulse when no capture is running. The value is smoothed
    /// so a sudden punch expands fast and a quiet frame relaxes slowly.
    /// </summary>
    private double EvaluateMusicScale(double deltaSeconds)
    {
        if (!_musicReactive.Enabled)
        {
            return 1;
        }

        var delta = double.IsNaN(deltaSeconds) || deltaSeconds < 0
            ? 0
            : Math.Min(deltaSeconds, MaxMusicStepSeconds);
        var snapshot = _musicEnergy?.Read() ?? MusicEnergySnapshot.Unavailable;
        double pulse;
        if (snapshot.IsAudioAvailable)
        {
            pulse = MusicReactiveMapping.LinePulse(snapshot.Level, snapshot.Punch);
        }
        else
        {
            if (_musicReactive.SyntheticPreview)
            {
                _previewBeatClock += delta;
                if (_previewBeatClock >= 0.5)
                {
                    _previewBeatClock -= 0.5;
                    _fallbackPulse = 1;
                }
            }

            pulse = _fallbackPulse;
        }

        _fallbackPulse = Math.Max(0, _fallbackPulse - delta / 0.18);
        var tau = pulse > _linePulse ? 0.04 : 0.18;
        _linePulse += (pulse - _linePulse) * (1 - Math.Exp(-delta / tau));
        return MusicReactiveMapping.LineScale(
            _linePulse,
            _musicReactive.Intensity,
            _musicReactive.MaxLineScale);
    }

    private void BuildMotion()
    {
        _floatAmplitude = Math.Clamp(_settings.FloatAmplitude, 0, 16) * _textureScale;
        _shakeAmplitude = Math.Clamp(_settings.ShakeAmplitude, 0, 8) * _textureScale;
        _motionMode = _settings.Mode;
        _hasFloat = _floatAmplitude > 0;
        _hasShake = _shakeAmplitude > 0
            && (_motionMode == MotionMode.WholeLine || _glyphCount > 0);
        if (!_hasFloat && !_hasShake)
        {
            return;
        }

        _motionControllable = true;
        var speed = Math.Clamp(_settings.FloatSpeed, 0.2, 2.5);
        _floatPeriod =
            (MinFloatPeriodSeconds + _random.NextDouble() * (MaxFloatPeriodSeconds - MinFloatPeriodSeconds))
            / speed;
        _floatPhaseX = _random.NextDouble() * Math.Tau;
        _floatPhaseY = _random.NextDouble() * Math.Tau;
        _floatPhaseRotate = _random.NextDouble() * Math.Tau;

        _shakePeriod =
            (MinShakePeriodMs + _random.NextDouble() * (MaxShakePeriodMs - MinShakePeriodMs)) / 1000.0;
        _shakePhaseX = new double[_glyphCount];
        _shakePhaseY = new double[_glyphCount];
        for (var i = 0; i < _glyphCount; i++)
        {
            _shakePhaseX[i] = _random.NextDouble() * Math.Tau;
            _shakePhaseY[i] = _random.NextDouble() * Math.Tau;
        }

        _lineShakePhaseX = _random.NextDouble() * Math.Tau;
        _lineShakePhaseY = _random.NextDouble() * Math.Tau;

        if (_motionMode == MotionMode.PerCharacter)
        {
            _glyphFloatPeriod = new double[_glyphCount];
            _glyphFloatPhaseX = new double[_glyphCount];
            _glyphFloatPhaseY = new double[_glyphCount];
            for (var i = 0; i < _glyphCount; i++)
            {
                _glyphFloatPeriod[i] =
                    (MinFloatPeriodSeconds + _random.NextDouble() * (MaxFloatPeriodSeconds - MinFloatPeriodSeconds))
                    / speed;
                _glyphFloatPhaseX[i] = _random.NextDouble() * Math.Tau;
                _glyphFloatPhaseY[i] = _random.NextDouble() * Math.Tau;
            }
        }

        // The source starts the motion immediately; hidden/fullscreen paths
        // stop it explicitly through SetMotionEnabled(false).
        _motionEnabled = true;
    }

    private void AdvanceMotion(double deltaSeconds)
    {
        if (!_motionControllable || !_motionEnabled)
        {
            return;
        }

        var delta = deltaSeconds;
        if (double.IsNaN(delta) || delta < 0)
        {
            delta = 0;
        }
        else if (delta > MaxMotionStepSeconds)
        {
            delta = MaxMotionStepSeconds;
        }

        _motionTime += delta;
    }

    private void ComputeMotion()
    {
        _lineMotionX = 0;
        _lineMotionY = 0;
        _lineMotionRotation = 0;
        if (_glyphMotionX.Length != _glyphCount)
        {
            _glyphMotionX = new double[_glyphCount];
            _glyphMotionY = new double[_glyphCount];
        }
        else
        {
            Array.Clear(_glyphMotionX);
            Array.Clear(_glyphMotionY);
        }

        if (!_motionControllable)
        {
            return;
        }

        var t = _motionTime;
        if (_motionMode == MotionMode.WholeLine)
        {
            var phase = Math.Tau * t / _floatPeriod;
            var floatX = _hasFloat ? _floatAmplitude * 0.6 * Math.Sin(phase + _floatPhaseX) : 0;
            var floatY = _hasFloat ? _floatAmplitude * Math.Sin(phase + _floatPhaseY) : 0;
            var shakeX = _hasShake ? _shakeAmplitude * ShakeNoise(t, _lineShakePhaseX) : 0;
            var shakeY = _hasShake ? _shakeAmplitude * ShakeNoise(t, _lineShakePhaseY) : 0;

            _lineMotionX = floatX + shakeX;
            _lineMotionY = floatY + shakeY;
            _lineMotionRotation =
                (_hasFloat ? FloatRotationAmplitude * Math.Sin(phase + _floatPhaseRotate) : 0)
                + (_hasShake ? _shakeAmplitude * 0.25 * ShakeNoise(t, _lineShakePhaseX + 1.3) : 0);
            return;
        }

        // Per-character mode: the sentence stays still and every glyph drifts
        // and trembles on its own clock.
        for (var i = 0; i < _glyphCount; i++)
        {
            var slowX = _hasFloat
                ? _floatAmplitude * 0.35 * Math.Sin(
                    Math.Tau * t / _glyphFloatPeriod[i] + _glyphFloatPhaseX[i])
                : 0;
            var slowY = _hasFloat
                ? _floatAmplitude * Math.Sin(
                    Math.Tau * t / _glyphFloatPeriod[i] + _glyphFloatPhaseY[i])
                : 0;
            var fastX = _hasShake
                ? _shakeAmplitude * ShakeNoise(t, _shakePhaseX[i])
                : 0;
            var fastY = _hasShake
                ? _shakeAmplitude * ShakeNoise(t, _shakePhaseY[i])
                : 0;

            _glyphMotionX[i] = slowX + fastX;
            _glyphMotionY[i] = slowY + fastY;
        }
    }

    /// <summary>
    /// Two incommensurate sine frequencies produce a fast, non-repeating
    /// tremble instead of a smooth pendulum.
    /// </summary>
    private double ShakeNoise(double t, double phase)
    {
        var shakePhase = Math.Tau * t / _shakePeriod;
        var fastPhase = Math.Tau * t / (_shakePeriod * 0.57);
        return 0.65 * Math.Sin(shakePhase + phase)
            + 0.35 * Math.Sin(fastPhase + phase * 1.7);
    }

    private static GlyphFrame EvaluatePop(PopAnimation? pop, TimeSpan now, double restingRotation)
    {
        if (pop is null)
        {
            return new GlyphFrame(1, restingRotation, 0, 0, 0, false);
        }

        if (!pop.Animate)
        {
            return new GlyphFrame(1, restingRotation, 0, 0, 1, true);
        }

        var p = Progress((now - pop.Start).TotalMilliseconds, pop.DurationMs);
        var fade = WpfEasing.QuadraticOut(p);
        return pop.Kind switch
        {
            PopKind.Elastic => new GlyphFrame(
                0.3 + 0.7 * WpfEasing.BackOut(p, 0.45),
                restingRotation,
                0,
                0,
                fade,
                true),
            PopKind.Rotate => new GlyphFrame(
                1,
                pop.RotationFrom + (restingRotation - pop.RotationFrom) * WpfEasing.CubicOut(p),
                0,
                0,
                fade,
                true),
            PopKind.FlyIn => new GlyphFrame(
                1,
                restingRotation,
                pop.FlyX * (1 - fade),
                pop.FlyY * (1 - fade),
                fade,
                true),
            _ => new GlyphFrame(1, restingRotation, 0, 0, fade, true),
        };
    }

    private GlyphFrame ApplyGlyphExit(GlyphFrame frame, int index, TimeSpan now)
    {
        if (_exit is null || index >= _exit.Glyphs.Length)
        {
            return frame;
        }

        var effect = _exit.Effect;
        if (effect != ExitEffect.Scatter && effect != ExitEffect.ReversePerCharacter)
        {
            return frame;
        }

        var glyph = _exit.Glyphs[index];
        var elapsed = ElapsedMs(now) - glyph.DelayMs;
        var move = WpfEasing.QuadraticOut(Progress(elapsed, glyph.DurationMs));
        var fade = WpfEasing.QuadraticOut(Progress(elapsed, glyph.OpacityDurationMs));

        return frame with
        {
            OffsetX = frame.OffsetX + glyph.Dx * move,
            OffsetY = frame.OffsetY + glyph.Dy * move,
            Scale = frame.Scale * (1 + (glyph.Scale - 1) * move),
            Rotation = frame.Rotation + glyph.Rotation * move,
            Opacity = frame.Opacity * (1 - fade),

            // Scatter and reverse use the old per-glyph transform group, where
            // the displacement is translated before the scale and rotation, so
            // the offset must shrink and rotate with the glyph.
            TransformOffset = true,
        };
    }

    private double EvaluateLineOpacity(TimeSpan now)
    {
        if (_exit is null)
        {
            return 1;
        }

        return _exit.Effect switch
        {
            // The old window fade used QuadraticEase EaseIn, i.e. 1 - t².
            ExitEffect.Fade => 1 - Square(Progress(ElapsedMs(now), _exit.LineDurationMs)),
            ExitEffect.FloatUp => 1 - WpfEasing.QuadraticOut(
                Progress(ElapsedMs(now), _exit.LineDurationMs)),
            ExitEffect.Shrink => 1 - WpfEasing.QuadraticOut(
                Progress(ElapsedMs(now), _exit.LineDurationMs)),
            ExitEffect.Dust => 0,
            _ => 1,
        };
    }

    private double EvaluateTranslation(TimeSpan now)
    {
        if (_plan.Translation is null)
        {
            return 0;
        }

        var translation = 0.0;
        if (_translationStart is { } start)
        {
            translation = _plan.TranslationOpacity * WpfEasing.QuadraticOut(
                Progress((now - start).TotalMilliseconds, TranslationDurationMs));
        }

        if (_exit is { TranslationFadeMs: { } fadeMs } exit)
        {
            translation *= 1 - WpfEasing.QuadraticOut(
                Progress(ElapsedMs(now), fadeMs));
        }

        return translation;
    }

    private double ElapsedMs(TimeSpan now) =>
        _exit is null ? 0 : (now - _exit.Start).TotalMilliseconds;

    private static double Progress(double elapsedMs, double durationMs) =>
        durationMs <= 0 ? 1 : Math.Clamp(elapsedMs / durationMs, 0, 1);

    private static double Square(double value) => value * value;

    private double NextRandomUnit() => _random.NextDouble() * 2 - 1;

    private enum PopKind
    {
        Fade,
        Elastic,
        Rotate,
        FlyIn,
    }

    private sealed class GlyphState
    {
        public PopAnimation? Pop { get; set; }

        public double EnergyScale { get; set; } = 1;
    }

    private sealed record PopAnimation(
        PopKind Kind,
        bool Animate,
        TimeSpan Start,
        double DurationMs,
        double RotationFrom,
        double FlyX,
        double FlyY);

    private readonly record struct GlyphExit(
        double Dx,
        double Dy,
        double Scale,
        double Rotation,
        double DelayMs,
        double DurationMs,
        double OpacityDurationMs);

    private sealed record ExitState(
        ExitEffect Effect,
        TimeSpan Start,
        double EndMs,
        double LineDurationMs,
        GlyphExit[] Glyphs,
        double? TranslationFadeMs);
}
