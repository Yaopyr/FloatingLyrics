namespace FloatingLyrics.Core.Playback;

public class TrackFingerprintTests
{
    [Fact]
    public void Create_JoinsTitleAndArtist()
    {
        Assert.Equal("晴天|周杰伦", TrackFingerprint.Create("晴天", "周杰伦"));
    }

    [Fact]
    public void Create_TrimsWhitespaceAroundFields()
    {
        Assert.Equal("晴天|周杰伦", TrackFingerprint.Create(" 晴天 ", " 周杰伦 "));
    }

    [Fact]
    public void Create_UsesEmptyArtistWhenMissing()
    {
        Assert.Equal("晴天|", TrackFingerprint.Create("晴天", null));
    }

    [Fact]
    public void Create_SameTrack_ProducesSameFingerprint()
    {
        var first = TrackFingerprint.Create("晴天", "周杰伦");
        var second = TrackFingerprint.Create("晴天", "周杰伦");

        Assert.Equal(first, second);
    }

    [Fact]
    public void Create_BothEmpty_YieldsEmptyIdentity()
    {
        Assert.Equal(string.Empty, TrackFingerprint.Create(string.Empty, string.Empty));
        Assert.Equal(string.Empty, TrackFingerprint.Create(null, null));
        Assert.Equal(string.Empty, TrackFingerprint.Create("   ", "  "));
    }

    [Fact]
    public void Create_EmptyIdentity_DoesNotCollideWithRealTrack()
    {
        var empty = TrackFingerprint.Create(string.Empty, string.Empty);

        Assert.NotEqual(empty, TrackFingerprint.Create("晴天", "周杰伦"));
        Assert.NotEqual(empty, TrackFingerprint.Create("晴天", null));
    }
}
