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
}
