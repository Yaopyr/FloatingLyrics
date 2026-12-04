using FloatingLyrics.App.Audio;

namespace FloatingLyrics.App.Tests.Audio;

public class MusicCaptureGateTests
{
    [Fact]
    public void OpensImmediatelyAndClosesAfterStopDelay()
    {
        var gate = new MusicCaptureGate(TimeSpan.FromSeconds(2));

        Assert.False(gate.IsOpen(0));

        gate.SetDesired(true, 0);
        Assert.True(gate.IsOpen(0));

        gate.SetDesired(false, 1000);
        Assert.True(gate.IsOpen(2999));
        Assert.False(gate.IsOpen(3000));

        gate.SetDesired(true, 2500);
        Assert.True(gate.IsOpen(2500));

        gate.SetDesired(false, 2600);
        gate.SetDesired(true, 3000);
        Assert.True(gate.IsOpen(5000));
    }
}
