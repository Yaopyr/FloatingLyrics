using FloatingLyrics.App.Infrastructure;

namespace FloatingLyrics.App.Tests.Infrastructure;

/// <summary>
/// The launcher must skip direct window control below medium integrity, where
/// UIPI silently drops ShowWindow/SetWindowPos messages sent to the client.
/// </summary>
public class NeteaseLauncherTests
{
    [Fact]
    public void IsIntegritySufficient_RejectsLowIntegrity()
    {
        Assert.False(NeteaseLauncher.IsIntegritySufficient(0x1000));
    }

    [Theory]
    [InlineData(0x2000)]
    [InlineData(0x3000)]
    public void IsIntegritySufficient_AcceptsMediumAndAbove(int integrityRid)
    {
        Assert.True(NeteaseLauncher.IsIntegritySufficient(integrityRid));
    }

    [Fact]
    public void CurrentIntegrityRid_ReportsThisProcess()
    {
        var integrityRid = NeteaseLauncher.CurrentIntegrityRid();

        // Test runners here execute at low integrity because the local security
        // suite sandboxes binaries under the user profile; medium is the normal case.
        Assert.True(
            integrityRid == 0x1000 || integrityRid >= 0x2000,
            $"unexpected integrity 0x{integrityRid:X}");
    }
}
