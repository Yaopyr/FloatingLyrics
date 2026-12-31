using FloatingLyrics.App.Infrastructure.NeteaseMemory;

namespace FloatingLyrics.App.Tests.Infrastructure;

/// <summary>
/// Locks which memory-clock read classifications advance the backoff ladder:
/// attach and scan failures count; missing process and 32-bit do not.
/// </summary>
public class NeteaseBackoffPolicyTests
{
    [Theory]
    [InlineData(NeteaseMemoryStatus.AttachFailed)]
    [InlineData(NeteaseMemoryStatus.ScanFailed)]
    public void RecordsFailure_AdvancesBackoff(NeteaseMemoryStatus status)
    {
        Assert.True(NeteaseBackoffPolicy.RecordsFailure(status));
    }

    [Theory]
    [InlineData(NeteaseMemoryStatus.Hit)]
    [InlineData(NeteaseMemoryStatus.ProcessNotFound)]
    [InlineData(NeteaseMemoryStatus.ThirtyTwoBit)]
    public void RecordsFailure_DoesNotCount(NeteaseMemoryStatus status)
    {
        Assert.False(NeteaseBackoffPolicy.RecordsFailure(status));
    }
}
