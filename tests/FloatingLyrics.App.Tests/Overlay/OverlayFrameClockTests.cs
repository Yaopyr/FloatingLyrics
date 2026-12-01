using FloatingLyrics.App.Overlay.Rendering;

namespace FloatingLyrics.App.Tests.Overlay;

/// <summary>
/// The shared frame clock only needs its lifecycle locked down: it starts, stops
/// and reports <see cref="OverlayFrameClock.IsRunning"/> without waiting for a
/// dispatcher tick.
/// </summary>
public class OverlayFrameClockTests
{
    [StaFact]
    public void StartAndStop_ToggleIsRunning()
    {
        using var clock = new OverlayFrameClock();

        Assert.False(clock.IsRunning);

        clock.Start();
        Assert.True(clock.IsRunning);

        // Starting an already running clock is a no-op.
        clock.Start();
        Assert.True(clock.IsRunning);

        clock.Stop();
        Assert.False(clock.IsRunning);

        clock.Stop();
        Assert.False(clock.IsRunning);

        clock.Start();
        clock.Dispose();
        Assert.False(clock.IsRunning);
    }
}
