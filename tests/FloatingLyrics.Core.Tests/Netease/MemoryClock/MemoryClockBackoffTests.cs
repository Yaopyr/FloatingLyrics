using FloatingLyrics.Core.Netease.MemoryClock;

namespace FloatingLyrics.Core.Tests.Netease.MemoryClock;

public class MemoryClockBackoffTests
{
    [Fact]
    public void Backoff_Advances_Tier_5s_15s_60s_ThenHoldsAt60s()
    {
        var backoff = new MemoryClockBackoff();

        Assert.Equal(TimeSpan.FromSeconds(5), backoff.CurrentDelay);

        backoff.RecordFailure();
        Assert.Equal(TimeSpan.FromSeconds(15), backoff.CurrentDelay);

        backoff.RecordFailure();
        Assert.Equal(TimeSpan.FromSeconds(60), backoff.CurrentDelay);

        backoff.RecordFailure();
        Assert.Equal(TimeSpan.FromSeconds(60), backoff.CurrentDelay);
        Assert.Equal(2, backoff.TierIndex);
    }

    [Fact]
    public void Backoff_RecordSuccess_Resets_ToFirstTier()
    {
        var backoff = new MemoryClockBackoff();
        backoff.RecordFailure();
        backoff.RecordFailure();

        backoff.RecordSuccess();

        Assert.Equal(TimeSpan.FromSeconds(5), backoff.CurrentDelay);
    }

    [Fact]
    public void Backoff_Reset_Resets_OnProcessRestartOrSwitchReopen()
    {
        var backoff = new MemoryClockBackoff();
        backoff.RecordFailure();
        backoff.RecordFailure();

        backoff.Reset();

        Assert.Equal(TimeSpan.FromSeconds(5), backoff.CurrentDelay);
    }
}
