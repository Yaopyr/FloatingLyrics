using FloatingLyrics.Core.Audio;

namespace FloatingLyrics.Core.Audio;

public class MusicEnergyAnalyzerTests
{
    private const int SampleRate = 48000;
    private const int Channels = 2;

    [Fact]
    public void Silence_StartsAtZeroAndIsSilent()
    {
        var analyzer = new MusicEnergyAnalyzer(SampleRate, Channels);

        var frame = analyzer.Analyze(new float[2048]);

        Assert.True(frame.IsSilent);
        Assert.Equal(0, frame.Level);
        Assert.Equal(0, frame.Punch);
    }

    [Fact]
    public void SteadyBassTone_RaisesLevelAndSettlesPunch()
    {
        var analyzer = new MusicEnergyAnalyzer(SampleRate, Channels);

        var frame = Feed(analyzer, hz: 60, amplitude: 0.5, seconds: 2.0);

        Assert.False(frame.IsSilent);
        Assert.True(frame.Level > 0.8, $"Level was {frame.Level}");
        Assert.True(frame.Punch < 0.05, $"Punch was {frame.Punch}");
    }

    [Fact]
    public void BassBurst_ProducesPunchThatDecays()
    {
        var analyzer = new MusicEnergyAnalyzer(SampleRate, Channels);
        Feed(analyzer, hz: 60, amplitude: 0.02, seconds: 1.0);

        var burst = Feed(analyzer, hz: 60, amplitude: 0.5, seconds: 0.1);
        Assert.True(burst.Punch > 0.5, $"Burst punch was {burst.Punch}");

        var after = Feed(analyzer, hz: 60, amplitude: 0.02, seconds: 1.0);
        Assert.True(after.Punch < 0.05, $"Punch after decay was {after.Punch}");
    }

    [Fact]
    public void QuietSignal_IsNormalizedLikeLoudSignal()
    {
        var quiet = new MusicEnergyAnalyzer(SampleRate, Channels);
        var loud = new MusicEnergyAnalyzer(SampleRate, Channels);

        var quietFrame = Feed(quiet, hz: 60, amplitude: 0.01, seconds: 2.0);
        var loudFrame = Feed(loud, hz: 60, amplitude: 0.5, seconds: 2.0);

        Assert.True(quietFrame.Level > 0.8, $"Quiet level was {quietFrame.Level}");
        Assert.True(loudFrame.Level > 0.8, $"Loud level was {loudFrame.Level}");
    }

    [Fact]
    public void EmptyInput_DoesNotThrow()
    {
        var analyzer = new MusicEnergyAnalyzer(SampleRate, Channels);

        var frame = analyzer.Analyze(ReadOnlySpan<float>.Empty);

        Assert.True(frame.IsSilent);
        Assert.Equal(0, frame.Level);
    }

    [Fact]
    public void Decay_AdvancesTheEnvelopeWithoutSamples()
    {
        var analyzer = new MusicEnergyAnalyzer(SampleRate, Channels);
        Feed(analyzer, hz: 60, amplitude: 0.5, seconds: 2.0);

        var decayed = analyzer.Decay(SampleRate / 2);

        Assert.True(decayed.Level < 0.9);
        Assert.True(analyzer.Decay(SampleRate * 2).Level < 0.1);
    }

    [Fact]
    public void Decay_ForgetsBassHistorySoPunchRecoversAfterSilence()
    {
        var reused = new MusicEnergyAnalyzer(SampleRate, Channels);
        Feed(reused, hz: 60, amplitude: 0.5, seconds: 2.0);
        reused.Decay(SampleRate * 3);

        var fresh = new MusicEnergyAnalyzer(SampleRate, Channels);

        var reusedBurst = Feed(reused, hz: 60, amplitude: 0.5, seconds: 0.1);
        var freshBurst = Feed(fresh, hz: 60, amplitude: 0.5, seconds: 0.1);

        Assert.True(reusedBurst.Punch > 0.5, $"Reused punch was {reusedBurst.Punch}");
        Assert.True(
            Math.Abs(reusedBurst.Punch - freshBurst.Punch) < 0.05,
            $"Reused punch {reusedBurst.Punch} vs fresh {freshBurst.Punch}");
    }

    private static MusicEnergyFrame Feed(
        MusicEnergyAnalyzer analyzer,
        double hz,
        double amplitude,
        double seconds)
    {
        const int frames = 1024;
        var samples = new float[frames * Channels];
        var totalFrames = (int)(seconds * SampleRate);
        var step = 2 * Math.PI * hz / SampleRate;
        var frame = default(MusicEnergyFrame);

        for (var offset = 0; offset < totalFrames; offset += frames)
        {
            var count = Math.Min(frames, totalFrames - offset);
            for (var i = 0; i < count; i++)
            {
                var value = (float)(Math.Sin(step * (offset + i)) * amplitude);
                for (var c = 0; c < Channels; c++)
                {
                    samples[i * Channels + c] = value;
                }
            }

            frame = analyzer.Analyze(samples.AsSpan(0, count * Channels));
        }

        return frame;
    }
}
