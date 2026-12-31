using FloatingLyrics.App.Playback;

namespace FloatingLyrics.App.Tests.Playback;

/// <summary>
/// Locks the memory-snapshot delivery rule: only the view selected to the exact
/// NetEase session receives the replayed snapshot; other sessions and nulls
/// stay excluded.
/// </summary>
public class NetEaseMemoryDeliveryTests
{
    [Fact]
    public void SameSession_ReceivesMemorySnapshot()
    {
        var session = new object();

        Assert.True(NetEaseMemoryDelivery.ReceivesNetEaseMemory(session, session));
    }

    [Fact]
    public void DifferentSession_DoesNotReceiveMemorySnapshot()
    {
        var netease = new object();
        var other = new object();

        Assert.False(NetEaseMemoryDelivery.ReceivesNetEaseMemory(other, netease));
    }

    [Fact]
    public void MissingSession_DoesNotReceiveMemorySnapshot()
    {
        var netease = new object();

        Assert.False(NetEaseMemoryDelivery.ReceivesNetEaseMemory(null, netease));
        Assert.False(NetEaseMemoryDelivery.ReceivesNetEaseMemory(new object(), null));
        Assert.False(NetEaseMemoryDelivery.ReceivesNetEaseMemory(null, null));
    }
}
