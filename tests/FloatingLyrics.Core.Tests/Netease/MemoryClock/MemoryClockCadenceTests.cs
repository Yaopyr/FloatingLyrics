using FloatingLyrics.Core.Netease.MemoryClock;

namespace FloatingLyrics.Core.Tests.Netease.MemoryClock;

public class MemoryClockCadenceTests
{
    [Fact]
    public void Cadence_Playing_Is_233ms()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(233), MemoryClockCadence.Playing);
        Assert.Equal(TimeSpan.FromMilliseconds(233), MemoryClockCadence.ForStatus(1));
    }

    [Fact]
    public void Cadence_Paused_Is_1_5s()
    {
        Assert.Equal(TimeSpan.FromMilliseconds(1500), MemoryClockCadence.Paused);
        Assert.Equal(TimeSpan.FromMilliseconds(1500), MemoryClockCadence.ForStatus(2));
    }

    [Fact]
    public void Cadence_OtherStatus_FallsBack_To_Idle_2s()
    {
        Assert.Equal(TimeSpan.FromSeconds(2), MemoryClockCadence.Idle);
        Assert.Equal(TimeSpan.FromSeconds(2), MemoryClockCadence.ForStatus(0));
        Assert.Equal(TimeSpan.FromSeconds(2), MemoryClockCadence.ForStatus(3));
        Assert.Equal(TimeSpan.FromSeconds(2), MemoryClockCadence.ForStatus(4));
    }
}
