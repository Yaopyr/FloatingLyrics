namespace FloatingLyrics.Core.Matching;

public class SongMatcherTests
{
    [Fact]
    public void Match_PrefersSameArtistAndDuration_OverWrongLiveVersion()
    {
        var now = new NowPlayingSong("起风了 (Live)", "买辣椒也用券", TimeSpan.FromSeconds(325));
        var candidates = new[]
        {
            new SongCandidate(1, "起风了 (Live)", "买辣椒也用券", TimeSpan.FromSeconds(365)),
            new SongCandidate(2, "起风了", "买辣椒也用券", TimeSpan.FromSeconds(325)),
            new SongCandidate(3, "起风了", "其他歌手", TimeSpan.FromSeconds(325)),
        };

        Assert.Equal(2, SongMatcher.Match(now, candidates)!.Id);
    }

    [Fact]
    public void Match_ReturnsNullWhenNothingClose()
    {
        var now = new NowPlayingSong("晴天", "周杰伦", TimeSpan.FromSeconds(269));
        var candidates = new[]
        {
            new SongCandidate(1, "稻香", "周杰伦", TimeSpan.FromSeconds(223)),
            new SongCandidate(2, "七里香", "林俊杰", TimeSpan.FromSeconds(299)),
        };

        Assert.Null(SongMatcher.Match(now, candidates));
        Assert.Null(SongMatcher.Match(now, Array.Empty<SongCandidate>()));
    }

    [Fact]
    public void Match_WithoutDuration_UsesTitleAndArtist()
    {
        var now = new NowPlayingSong("起风了", "买辣椒也用券", TimeSpan.Zero);
        var candidates = new[]
        {
            new SongCandidate(1, "起风了 (Live)", "买辣椒也用券", TimeSpan.FromSeconds(365)),
            new SongCandidate(2, "起风了", "其他歌手", TimeSpan.FromSeconds(325)),
        };

        Assert.Equal(1, SongMatcher.Match(now, candidates)!.Id);
    }

    [Fact]
    public void Match_BreaksTie_ByDurationProximity()
    {
        var now = new NowPlayingSong("起风了", "买辣椒也用券", TimeSpan.FromSeconds(325));
        var candidates = new[]
        {
            new SongCandidate(1, "起风了", "买辣椒也用券", TimeSpan.FromSeconds(340)),
            new SongCandidate(2, "起风了", "买辣椒也用券", TimeSpan.FromSeconds(327)),
        };

        Assert.Equal(2, SongMatcher.Match(now, candidates)!.Id);
    }
}
