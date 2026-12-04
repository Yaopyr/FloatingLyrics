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

    [Theory]
    [InlineData(1, new byte[] { 0x00, 0x10, 0x00, 0x00 })]
    [InlineData(2, new byte[] { 0x10, 0x00, 0x00, 0x00, 0x00, 0x10, 0x00, 0x00 })]
    public void TryParseIntegritySid_ReadsTheLastSubAuthority(byte subAuthorityCount, byte[] subAuthorities)
    {
        var sid = BuildSid(subAuthorityCount, subAuthorities);

        Assert.True(NeteaseLauncher.TryParseIntegritySid(sid, out var integrityRid));
        Assert.Equal(0x1000, integrityRid);
    }

    [Fact]
    public void TryParseIntegritySid_RejectsTruncatedBuffer()
    {
        var sid = BuildSid(2, new byte[] { 0x10, 0x00, 0x00, 0x00 });

        Assert.False(NeteaseLauncher.TryParseIntegritySid(sid, out _));
    }

    [Fact]
    public void TryParseIntegritySid_RejectsZeroSubAuthorities()
    {
        var sid = BuildSid(0, Array.Empty<byte>());

        Assert.False(NeteaseLauncher.TryParseIntegritySid(sid, out _));
    }

    private static byte[] BuildSid(byte subAuthorityCount, byte[] subAuthorities)
    {
        var sid = new byte[8 + subAuthorities.Length];
        sid[0] = 1;
        sid[1] = subAuthorityCount;
        subAuthorities.CopyTo(sid, 8);
        return sid;
    }
}
