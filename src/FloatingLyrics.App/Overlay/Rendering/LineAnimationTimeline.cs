using FloatingLyrics.App.Overlay;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Lyrics;

namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// Pure time function for one lyric line: the per-glyph pops, the ambient
/// float/shake drift, the translation fade and the nine exit effects (six
/// classic plus three glitch), all sampled per frame by the software
/// compositor. The seed feeds every random value so playback is deterministic.
/// </summary>
public sealed class LineAnimationTimeline
{
    // The entry bounce is a layered overlay, not a visibility switch: its
    // duration derives from the unit's own singing window, clamped and divided
    // by the animation speed multiplier. A missing/zero unit duration falls
    // back to the default below.
    private const double MinPopDurationMs = 160;
    private const double MaxPopDurationMs = 420;
    private const double PopDurationFactor = 0.8;
    private const double DefaultUnitDurationMs = 300;
    private const double MinFlyDistance = 40;
    private const double MaxFlyDistance = 120;
    private const double TranslationDurationMs = 300;
    private const double FloatRotationAmplitude = 0.6;
    private const double MinFloatPeriodSeconds = 6;
    private const double MaxFloatPeriodSeconds = 12;
    private const double MinShakePeriodMs = 90;
    private const double MaxShakePeriodMs = 180;

    // A UI-thread stall must not jump the sine phases or the music envelope, so
    // a single per-frame step is capped exactly like the former DispatcherTimer
    // loop. Ambient motion and music energy share the same cap.
    private const double MaxFrameStepSeconds = 0.06;

    // The dust loop is hard-capped at 2.1 s; the particles themselves are
    // owned by the compositor, this timeline only marks the start.
    private const double DustMaxSeconds = 2.1;

    // The ambient glitch texture and the display bursts share the motion clock
    // so pausing the animation also pauses the glitch, and neither can catch up
    // after a stall.
    private const double GlitchSeedPeriodSeconds = 0.12;
    private const double BurstStepSeconds = 0.06;
    private const double MinBurstSeconds = 0.12;
    private const double MaxBurstSeconds = 0.2;
    private const double MaxPersistentRgbSplitDip = 1.2;
    private const double MaxPersistentScanline = 0.18;
    private const double MaxPersistentStatic = 0.02;
    private const double BurstRgbSplitDip = 6;
    private const double BurstSliceShiftDip = 10;
    private const double BurstStaticAmount = 0.3;
    private const double BurstOpacityDip = 0.2;
    private const double RgbSplitDipCapScale = 12;
    private const double StaticAmountCap = 0.9;

    private readonly LineLayoutPlan _plan;
    private readonly AnimationSettings _settings;
    private readonly bool _motionAllowed;
    private readonly bool _wordWipeEnabled;
    private readonly bool _glitchEnabled;
    private readonly IReadOnlyCollection<GlitchBurstEffect> _glitchBurstEffects;
    private readonly IReadOnlyCollection<GlitchPersistentEffect> _glitchPersistentEffects;
    private readonly double _glitchIntensity;
    private readonly double _glitchIntervalSeconds;
    private readonly int _glitchSeedBase;
    private readonly int _burstSeed;
    private readonly Random? _burstRandom;
    private readonly Random _random;
    private readonly double _textureScale;
    private readonly int _glyphCount;
    private readonly GlyphState[] _glyphs;
    private readonly GlyphFrame[] _frames;
    private readonly LineSample _sample;
    private readonly Dictionary<int, int> _glyphIndexByUnit = [];
    private readonly double[] _fills;
    private LyricLine? _line;
    private TimeSpan? _playbackPosition;
    private TimeSpan? _lastSamplePosition;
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

    private double _glitchClock;
    private double _nextBurstStart;
    private double _burstEndClock;
    private TimeSpan _burstStart;
    private TimeSpan _burstEnd;
    private bool _burstScheduled;

    private TimeSpan? _translationStart;
    private ExitState? _exit;

    public LineAnimationTimeline(
        LineLayoutPlan plan,
        AnimationSettings settings,
        bool motionAllowed,
        int seed,
        IMusicEnergySource? musicEnergy = null,
        MusicReactiveOptions musicReactive = default,
        bool wordWipeEnabled = true)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(settings);

        _plan = plan;
        _settings = settings;
        _motionAllowed = motionAllowed;
        _wordWipeEnabled = wordWipeEnabled;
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

        // The glyph count never changes, so the frame array and the sample it
        // fills are allocated once and rewritten on every sample.
        _fills = new double[_glyphCount];
        _frames = new GlyphFrame[_glyphCount];
        _sample = new LineSample(_frames);

        if (motionAllowed)
        {
            BuildMotion();
        }

        // Glitch effects are opt-in and derive their seeds from the injected
        // seed instead of the shared random stream, so enabling them never
        // shifts the values drawn by the pops and the scatter/reverse exits.
        _glitchBurstEffects = motionAllowed ? settings.GlitchBurstEffects : [];
        _glitchPersistentEffects = motionAllowed ? settings.GlitchPersistentEffects : [];
        _glitchEnabled = motionAllowed
            && settings.GlitchIntensity > 0
            && (_glitchBurstEffects.Count > 0 || _glitchPersistentEffects.Count > 0);
        _glitchIntensity = Math.Clamp(settings.GlitchIntensity, 0, 1);
        _glitchIntervalSeconds = Math.Clamp(settings.GlitchIntervalSeconds, 3, 15);

        if (_glitchPersistentEffects.Count > 0)
        {
            _glitchSeedBase = DeriveGlitchSeed(seed);
        }

        // Only a selected burst component schedules bursts; a persistent-only
        // selection must not advance the burst stream.
        if (_glitchBurstEffects.Count > 0)
        {
            _burstSeed = DeriveBurstSeed(seed);
            _burstRandom = new Random(_burstSeed);
            _nextBurstStart = _glitchIntervalSeconds * (0.5 + _burstRandom.NextDouble() * 0.5);
        }

        // A line without float/shake still needs the clock when a glitch effect
        // is on; ApplyMotion may later pause it through SetMotionEnabled.
        if (_glitchEnabled)
        {
            _motionEnabled = true;
        }
    }

    /// <summary>
    /// Increments whenever a mutation can change the sampled output, so the
    /// manager can skip compositing a frame whose inputs did not change.
    /// <see cref="Sample"/> itself never changes it. When a glitch effect is
    /// enabled the 16 ms loop is also used to schedule the display bursts and
    /// refresh the persistent noise seed.
    /// </summary>
    public int FrameVersion { get; private set; }

    /// <summary>
    /// True while sampling can still change the picture: an animated pop, the
    /// translation fade, an exit or the ambient float/shake is still running.
    /// An enabled glitch effect keeps it true as well, because the 16 ms loop
    /// schedules the display bursts and refreshes the persistent noise seed.
    /// Set by the mutators and recomputed at the end of every
    /// <see cref="Sample"/>.
    /// </summary>
    public bool HasActiveFrame { get; private set; }

    /// <summary>
    /// Feeds the current song playback position for the line this timeline
    /// owns. With the word wipe off, fill never clips: visibility is owned by
    /// the per-unit Pop. With the wipe on, a null position (no document or no
    /// usable progress) shows the whole line at normal brightness instead of
    /// hiding every glyph; otherwise the wipe follows the unit singing windows.
    /// </summary>
    public void SetLineProgress(LyricLine? line, TimeSpan? position)
    {
        _line = line;
        _playbackPosition = position;

        if (!_wordWipeEnabled || line is null || position is null)
        {
            Array.Fill(_fills, 1.0);
            return;
        }

        var units = line.Units;
        if (units.Count == 0)
        {
            Array.Fill(_fills, LineProgress.Resolve(line, position.Value));
            return;
        }

        for (var i = 0; i < _glyphCount; i++)
        {
            var unitIndex = _plan.Glyphs[i].UnitIndex;
            _fills[i] = unitIndex < units.Count
                ? LineProgress.UnitRatio(units[unitIndex], position.Value)
                : 0;
        }
    }

    /// <summary>
    /// Starts the entry bounce of one glyph the first time it is called. The
    /// pop is a layered overlay animation: with the wipe on it layers over an
    /// already visible glyph; with the wipe off it is what reveals the glyph.
    /// A repeated call for a glyph that already has a state is a no-op
    /// (animated or static), so a seek that replays the line does not restart
    /// the bounce.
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
            state.Pop = new PopAnimation(PopKind.Neutral, false, now, 0, 0, 0, 0);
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

        var options = new List<PopKind>(3);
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

        if (options.Count == 0)
        {
            // All geometry bounces are off: the only entry motion is the wipe,
            // so the glyph rests in its neutral pose.
            state.Pop = new PopAnimation(PopKind.Neutral, false, now, 0, 0, 0, 0);
            FrameVersion++;
            HasActiveFrame = true;
            return;
        }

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
            PopDurationMs(unitIndex),
            rotationFrom,
            flyX,
            flyY);
        FrameVersion++;
        HasActiveFrame = true;
    }

    private double PopDurationMs(int unitIndex)
    {
        var unitDuration = DefaultUnitDurationMs;
        if (_line is { Units.Count: > 0 } && unitIndex < _line.Units.Count)
        {
            var unit = _line.Units[unitIndex];
            var duration = (unit.End - unit.AppearAt).TotalMilliseconds;
            if (duration > 0)
            {
                unitDuration = duration;
            }
        }

        var speed = Math.Clamp(_settings.Speed, 0.3, 2.0);
        return Math.Clamp(unitDuration * PopDurationFactor, MinPopDurationMs, MaxPopDurationMs) / speed;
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
    /// Freezes or resumes the shared animation clock: the ambient float/shake
    /// and the glitch clock both stop, so hiding or pausing the line never
    /// replays a missed burst. The clock is paused rather than reset, so
    /// resuming never snaps the glyphs back to rest.
    /// </summary>
    public void SetMotionEnabled(bool enabled)
    {
        if (_motionEnabled == enabled)
        {
            return;
        }

        _motionEnabled = enabled;
        if (_motionControllable || _glitchEnabled)
        {
            FrameVersion++;
            HasActiveFrame = true;
        }
    }

    /// <summary>
    /// Starts one exit effect. Fade, scatter, reverse, float-up, shrink and the
    /// glitch exits stop the ambient motion first; only dust keeps it running so
    /// the line keeps drifting while it crumbles.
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

        // The glitch exits derive every stepped value from this seed, drawn
        // once per exit so the whole exit replays identically for one timeline
        // seed. Non-glitch exits draw nothing and keep the old random stream.
        var burstSeed = effect switch
        {
            ExitEffect.GlitchRgbSplit or ExitEffect.GlitchSlice or ExitEffect.GlitchStatic
                => _random.Next(),
            _ => 0,
        };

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

            case ExitEffect.GlitchRgbSplit:
            case ExitEffect.GlitchSlice:
            case ExitEffect.GlitchStatic:
                lineDurationMs = Math.Max(100, durationMs);
                endMs = lineDurationMs;
                translationFadeMs = lineDurationMs;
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

        _exit = new ExitState(effect, now, endMs, lineDurationMs, glyphExits, translationFadeMs, burstSeed);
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
        AdvanceGlitch(deltaSeconds);
        ComputeMotion();

        for (var i = 0; i < _glyphCount; i++)
        {
            var resting = _plan.Glyphs[i].RestingRotation;
            var frame = EvaluatePop(_glyphs[i].Pop, now, resting);
            frame = frame with
            {
                Scale = frame.Scale * _glyphs[i].EnergyScale,
                // Without the wipe there is no partial progress: a glyph that
                // renders paints whole (the compositor weight stays 1).
                Fill = _wordWipeEnabled ? _fills[i] : 1.0,
            };

            if (_motionMode == MotionMode.PerCharacter)
            {
                frame = frame with
                {
                    OffsetX = frame.OffsetX + _glyphMotionX[i],
                    OffsetY = frame.OffsetY + _glyphMotionY[i],
                };
            }

            frame = ApplyGlyphExit(frame, i, now);

            // Without the word wipe a glyph stays hidden until its unit pops;
            // there is no in-progress wipe to reveal a partially sung glyph.
            if (!_wordWipeEnabled && _glyphs[i].Pop is null)
            {
                frame = frame with { Visible = false, Opacity = 0 };
            }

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
        _sample.Glitch = EvaluateGlitch(now);
        HasActiveFrame = ComputeActiveFrame(now);
        _lastSamplePosition = _playbackPosition;
        return _sample;
    }

    /// <summary>
    /// True while the next sample can still differ: ambient motion is running,
    /// an animated pop has not finished, the translation is still fading in or
    /// an exit has not completed. An enabled glitch effect also returns true,
    /// so the 16 ms loop keeps scheduling bursts and refreshing the persistent
    /// noise seed.
    /// </summary>
    private bool ComputeActiveFrame(TimeSpan now)
    {
        // A wipe in progress keeps producing frames until every glyph reaches
        // its rest state; the boundary moves only when the playback position
        // advances, so a paused or repeated same-time sample does not keep the
        // frame loop alive. With the wipe off there is no moving boundary, so
        // a position change must not hold the frame clock either (ADR-0010).
        if (_wordWipeEnabled
            && _playbackPosition is not null
            && _playbackPosition != _lastSamplePosition)
        {
            foreach (var fill in _fills)
            {
                if (fill > 0 && fill < 1)
                {
                    return true;
                }
            }
        }

        // A live energy source keeps changing the line scale every frame, so the
        // compositor must keep sampling even when the classic animations idle.
        if (_musicReactive.Enabled && _glyphCount > 0)
        {
            return true;
        }

        // Glitch needs the 16 ms clock to schedule bursts and refresh the
        // persistent noise seed even when float/shake are off.
        if (_glitchEnabled && _motionEnabled)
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
            : Math.Min(deltaSeconds, MaxFrameStepSeconds);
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
        else if (delta > MaxFrameStepSeconds)
        {
            delta = MaxFrameStepSeconds;
        }

        _motionTime += delta;
    }

    /// <summary>
    /// Advances the glitch clock with the same 60 ms cap as the motion clock,
    /// so a stalled UI thread cannot make the bursts or the texture jump.
    /// </summary>
    private void AdvanceGlitch(double deltaSeconds)
    {
        if (!_glitchEnabled || !_motionEnabled)
        {
            return;
        }

        var delta = deltaSeconds;
        if (double.IsNaN(delta) || delta < 0)
        {
            delta = 0;
        }
        else if (delta > MaxFrameStepSeconds)
        {
            delta = MaxFrameStepSeconds;
        }

        _glitchClock += delta;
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
        if (pop is null || !pop.Animate || pop.Kind == PopKind.Neutral)
        {
            return new GlyphFrame(1, restingRotation, 0, 0, 1, true);
        }

        var p = Progress((now - pop.Start).TotalMilliseconds, pop.DurationMs);
        var ease = WpfEasing.CubicOut(p);
        return pop.Kind switch
        {
            PopKind.Elastic => new GlyphFrame(
                0.3 + 0.7 * WpfEasing.BackOut(p, 0.45),
                restingRotation,
                0,
                0,
                1,
                true),
            PopKind.Rotate => new GlyphFrame(
                1,
                pop.RotationFrom + (restingRotation - pop.RotationFrom) * ease,
                0,
                0,
                1,
                true),
            PopKind.FlyIn => new GlyphFrame(
                1,
                restingRotation,
                pop.FlyX * (1 - ease),
                pop.FlyY * (1 - ease),
                1,
                true),
            _ => new GlyphFrame(1, restingRotation, 0, 0, 1, true),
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

        var p = Progress(ElapsedMs(now), _exit.LineDurationMs);
        return _exit.Effect switch
        {
            // The old window fade used QuadraticEase EaseIn, i.e. 1 - t².
            ExitEffect.Fade => 1 - Square(p),
            ExitEffect.FloatUp => 1 - WpfEasing.QuadraticOut(p),
            ExitEffect.Shrink => 1 - WpfEasing.QuadraticOut(p),
            ExitEffect.GlitchRgbSplit => p <= 0.4 ? 1 : 1 - (p - 0.4) / 0.6,
            ExitEffect.GlitchSlice => p <= 0.35 ? 1 : 1 - (p - 0.35) / 0.65,
            ExitEffect.GlitchStatic => 1 - p,
            ExitEffect.Dust => 0,
            _ => 1,
        };
    }

    /// <summary>
    /// Screen-space glitch parameters for the current frame. An exit owns the
    /// value while it runs, so its parameters stay predictable; otherwise the
    /// selected persistent components and display-burst components are
    /// combined. Everything is <see cref="GlitchFrame.None"/> when no component
    /// is selected or the clock is paused, so the compositor skips all passes.
    /// </summary>
    private GlitchFrame EvaluateGlitch(TimeSpan now)
    {
        if (_exit is not null)
        {
            return EvaluateExitGlitch(now);
        }

        if (!_glitchEnabled || !_motionEnabled)
        {
            return GlitchFrame.None;
        }

        var intensity = _glitchIntensity;
        var rgbSplit = 0.0;
        var sliceShift = 0.0;
        var staticAmount = 0.0;
        var lineShift = 0.0;
        var scanline = 0.0;
        var opacity = 1.0;
        var seed = 0;
        var active = false;

        if (_glitchPersistentEffects.Count > 0)
        {
            rgbSplit = _glitchPersistentEffects.Contains(GlitchPersistentEffect.RgbSplit)
                ? MaxPersistentRgbSplitDip * intensity
                : 0;
            scanline = _glitchPersistentEffects.Contains(GlitchPersistentEffect.Scanline)
                ? MaxPersistentScanline * intensity
                : 0;
            staticAmount = _glitchPersistentEffects.Contains(GlitchPersistentEffect.Static)
                ? MaxPersistentStatic * intensity
                : 0;
            seed = _glitchSeedBase + (int)(_glitchClock / GlitchSeedPeriodSeconds);
            active = true;
        }

        if (TryBurstEnvelope(now, out var envelope))
        {
            var step = (int)(_glitchClock / BurstStepSeconds);
            if (_glitchBurstEffects.Contains(GlitchBurstEffect.RgbSplit))
            {
                rgbSplit += BurstRgbSplitDip * intensity * envelope;
            }

            if (_glitchBurstEffects.Contains(GlitchBurstEffect.Slice))
            {
                sliceShift += BurstSliceShiftDip * intensity * envelope;
            }

            if (_glitchBurstEffects.Contains(GlitchBurstEffect.Static))
            {
                staticAmount += BurstStaticAmount * intensity * envelope;
            }

            if (_glitchBurstEffects.Contains(GlitchBurstEffect.LineShift))
            {
                lineShift += BurstLineShift(_burstSeed, step) * intensity * envelope;
            }

            if (_glitchBurstEffects.Contains(GlitchBurstEffect.OpacityDip))
            {
                opacity = 1 - BurstOpacityDip * intensity * envelope;
            }

            seed = _burstSeed + step;
            active = true;
        }

        if (!active)
        {
            return GlitchFrame.None;
        }

        return new GlitchFrame(
            Math.Min(rgbSplit, RgbSplitDipCapScale * intensity),
            sliceShift,
            Math.Min(staticAmount, StaticAmountCap),
            lineShift,
            scanline,
            opacity,
            seed);
    }

    /// <summary>
    /// Exit glitch parameters. The frame at exactly endMs still carries the
    /// last values; the effect is cleared only once the exit is past its end.
    /// </summary>
    private GlitchFrame EvaluateExitGlitch(TimeSpan now)
    {
        if (_exit is not { } exit)
        {
            return GlitchFrame.None;
        }

        var elapsed = (now - exit.Start).TotalMilliseconds;

        if (elapsed > exit.EndMs)
        {
            return GlitchFrame.None;
        }

        var p = Progress(elapsed, exit.LineDurationMs);
        return exit.Effect switch
        {
            ExitEffect.GlitchRgbSplit => new GlitchFrame(
                10 * WpfEasing.QuadraticOut(Math.Min(1, p / 0.4)),
                0,
                0,
                RgbSplitJolt(exit.BurstSeed, (int)(elapsed / 70)),
                0,
                1,
                0),
            ExitEffect.GlitchSlice => new GlitchFrame(
                0,
                16 * p,
                0,
                0,
                0,
                1,
                exit.BurstSeed + (int)(elapsed / 60)),
            ExitEffect.GlitchStatic => new GlitchFrame(
                0,
                0,
                0.85 * Math.Min(1, p / 0.7),
                0,
                0,
                1,
                exit.BurstSeed + (int)(elapsed / 60)),
            _ => GlitchFrame.None,
        };
    }

    /// <summary>
    /// Runs the burst scheduler and returns the sine envelope of the active
    /// burst. The next start lives on the glitch clock (so a pause survives),
    /// while the burst window lives on the sample clock, so a stalled frame or
    /// a seek never leaves a burst stuck on screen. Its timing draws use a
    /// dedicated stream, so sampling never advances the shared pop/exit stream.
    /// </summary>
    private bool TryBurstEnvelope(TimeSpan now, out double envelope)
    {
        envelope = 0;
        if (_burstRandom is not { } burstRandom)
        {
            return false;
        }

        if (_burstScheduled && now >= _burstEnd)
        {
            _burstScheduled = false;
            _nextBurstStart = _burstEndClock
                + _glitchIntervalSeconds * (0.6 + burstRandom.NextDouble() * 0.8);
        }

        if (!_burstScheduled && _glitchClock >= _nextBurstStart)
        {
            var duration = MinBurstSeconds
                + burstRandom.NextDouble() * (MaxBurstSeconds - MinBurstSeconds);
            _burstStart = now;
            _burstEnd = now + TimeSpan.FromSeconds(duration);
            _burstEndClock = _glitchClock + duration;
            _burstScheduled = true;
        }

        if (!_burstScheduled || now < _burstStart || now >= _burstEnd)
        {
            return false;
        }

        var durationSeconds = (_burstEnd - _burstStart).TotalSeconds;
        var p = durationSeconds <= 0 ? 1 : (now - _burstStart).TotalSeconds / durationSeconds;
        envelope = Math.Sin(Math.PI * Math.Clamp(p, 0, 1));
        return envelope > 0;
    }

    /// <summary>
    /// Derives the persistent-texture seed from the timeline seed without
    /// touching the shared random stream, so the pops and the exits keep the
    /// same values whether the glitch is on or off.
    /// </summary>
    private static int DeriveGlitchSeed(int seed) => unchecked(seed * 73856093 + 19349663);

    /// <summary>
    /// Derives the display-burst seed from the timeline seed, which also seeds
    /// the dedicated scheduler stream used by <see cref="TryBurstEnvelope"/>.
    /// </summary>
    private static int DeriveBurstSeed(int seed) => unchecked(seed * 83492791 + 49297);

    /// <summary>
    /// Signed whole-line jolt for a display burst, one step every 60 ms. The
    /// hash of the burst seed and the step keeps the magnitude in ±(2…5), so
    /// the line direction flips while the burst is visible.
    /// </summary>
    private static double BurstLineShift(int seed, int step)
    {
        var hash = unchecked(seed * 73856093 + step * 19349663);
        hash ^= hash >> 13;
        hash = unchecked(hash * (int)0x5bd1e995);
        hash ^= hash >> 15;
        var magnitude = 2 + (hash & 0x7FFFFFFF) % 4;
        return (hash & 1) == 0 ? magnitude : -magnitude;
    }

    /// <summary>
    /// Signed whole-line jolt for the rgb-split exit, one step every 70 ms.
    /// The hash of the exit seed and the step keeps the magnitude in ±(2…6),
    /// so the line never sits still while the effect is active.
    /// </summary>
    private static double RgbSplitJolt(int seed, int step)
    {
        var key = unchecked(seed + step);
        var hash = unchecked(key * 73856093);
        hash = unchecked(hash * (int)0x5bd1e995);
        hash ^= hash >> 15;
        var magnitude = 2 + (hash & 0x7FFFFFFF) % 5;
        return (hash & 1) == 0 ? magnitude : -magnitude;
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
        Neutral,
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
        double? TranslationFadeMs,
        int BurstSeed);
}
