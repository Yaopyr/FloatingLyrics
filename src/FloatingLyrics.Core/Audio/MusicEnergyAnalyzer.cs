namespace FloatingLyrics.Core.Audio;

public readonly record struct MusicEnergyFrame(double Level, double Punch, bool IsSilent);

public sealed class MusicEnergyAnalyzer
{
    private const double BassCutoffHz = 150.0;
    private const double ReferenceFloor = 0.002;
    private const double SilenceRmsThreshold = 0.001;

    // Smooths the packet RMS before the punch ratio to suppress the ±6% ripple that a
    // 1024-frame (~21 ms @48 kHz) RMS estimate shows on a steady 60 Hz bass line; without
    // it the steady-state punch never settles below 0.05. Cost: ~50 ms group delay, so very
    // short kicks are damped. If transients need restoring, lower this to 0.03-0.04 s and
    // rerun the steady-state Punch < 0.05 assertion; do not bypass it with max(bassFast, raw).
    private const double BassFastSeconds = 0.05;
    private const double LevelAttackSeconds = 0.03;
    private const double LevelReleaseSeconds = 0.25;
    private const double PunchAttackSeconds = 0.005;
    private const double PunchReleaseSeconds = 0.12;

    private readonly int _sampleRate;
    private readonly int _channels;
    private readonly double _bassAlpha;

    private double _lowState;
    private double _reference;
    private double _level;
    // Fast bass envelope fed by raw packet RMS; see BassFastSeconds for the ripple trade-off.
    private double _bassFast;
    private double _bassSlow;
    private double _punch;

    public MusicEnergyAnalyzer(int sampleRate, int channels)
    {
        if (sampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        }

        if (channels <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(channels));
        }

        _sampleRate = sampleRate;
        _channels = channels;
        _bassAlpha = 1 - Math.Exp(-2 * Math.PI * BassCutoffHz / sampleRate);
    }

    public MusicEnergyFrame Analyze(ReadOnlySpan<float> interleavedSamples)
    {
        var frameCount = interleavedSamples.Length / _channels;
        if (frameCount == 0)
        {
            return new MusicEnergyFrame(_level, _punch, true);
        }

        double sumSquares = 0;
        double bassSquares = 0;

        for (var frame = 0; frame < frameCount; frame++)
        {
            var offset = frame * _channels;
            var mono = 0.0;
            for (var channel = 0; channel < _channels; channel++)
            {
                mono += interleavedSamples[offset + channel];
            }

            mono /= _channels;

            _lowState += _bassAlpha * (mono - _lowState);

            sumSquares += mono * mono;
            bassSquares += _lowState * _lowState;
        }

        var fullRms = Math.Sqrt(sumSquares / frameCount);
        var rawBassRms = Math.Sqrt(bassSquares / frameCount);
        var packetSeconds = frameCount / (double)_sampleRate;

        _bassFast += (rawBassRms - _bassFast) * (1 - Math.Exp(-packetSeconds / BassFastSeconds));
        var bassRms = _bassFast;

        _reference += (fullRms - _reference) * (1 - Math.Exp(-packetSeconds / 4.0));
        if (_reference < ReferenceFloor)
        {
            _reference = ReferenceFloor;
        }

        var levelTarget = Math.Clamp(fullRms / _reference, 0, 1);
        var levelTau = levelTarget > _level ? LevelAttackSeconds : LevelReleaseSeconds;
        _level += (levelTarget - _level) * (1 - Math.Exp(-packetSeconds / levelTau));

        _bassSlow += (bassRms - _bassSlow) * (1 - Math.Exp(-packetSeconds / 0.35));
        var punchTarget = Math.Clamp(
            Math.Max(0, bassRms - _bassSlow) / Math.Max(_bassSlow, ReferenceFloor) * 2.5,
            0,
            1);
        var punchTau = punchTarget > _punch ? PunchAttackSeconds : PunchReleaseSeconds;
        _punch += (punchTarget - _punch) * (1 - Math.Exp(-packetSeconds / punchTau));

        return new MusicEnergyFrame(_level, _punch, fullRms < SilenceRmsThreshold);
    }

    public MusicEnergyFrame Decay(int frameCount)
    {
        if (frameCount <= 0)
        {
            return new MusicEnergyFrame(_level, _punch, true);
        }

        var packetSeconds = frameCount / (double)_sampleRate;

        // Silence must pull every envelope toward zero, not only the ones that are
        // returned: a stale _bassSlow would otherwise suppress the punch of the first
        // beat after a long pause, and a stale _reference would skew level on resume.
        _bassFast += (0 - _bassFast) * (1 - Math.Exp(-packetSeconds / BassFastSeconds));
        _bassSlow += (0 - _bassSlow) * (1 - Math.Exp(-packetSeconds / 0.35));
        _reference += (0 - _reference) * (1 - Math.Exp(-packetSeconds / 4.0));
        if (_reference < ReferenceFloor)
        {
            _reference = ReferenceFloor;
        }

        _level += (0 - _level) * (1 - Math.Exp(-packetSeconds / LevelReleaseSeconds));
        _punch += (0 - _punch) * (1 - Math.Exp(-packetSeconds / PunchReleaseSeconds));

        return new MusicEnergyFrame(_level, _punch, true);
    }

    public void Reset()
    {
        _lowState = 0;
        _reference = 0;
        _level = 0;
        _bassFast = 0;
        _bassSlow = 0;
        _punch = 0;
    }
}
