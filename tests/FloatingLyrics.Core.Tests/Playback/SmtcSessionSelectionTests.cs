namespace FloatingLyrics.Core.Playback;

public class SmtcSessionSelectionTests
{
    [Fact]
    public void Select_PrefersPlayingNetease()
    {
        var sessions = new[]
        {
            new SmtcSessionInfo(true, true, false, DateTimeOffset.UnixEpoch),
            new SmtcSessionInfo(true, true, true, DateTimeOffset.UnixEpoch),
            new SmtcSessionInfo(false, true, true, DateTimeOffset.UnixEpoch.AddHours(1)),
        };
        Assert.Equal(1, SmtcSessionSelection.Select(sessions, followAnyPlayer: false));
    }

    [Fact]
    public void Select_FollowAnyPlayer_AllowsOtherPlayers()
    {
        var sessions = new[] { new SmtcSessionInfo(false, true, true, DateTimeOffset.UnixEpoch) };
        Assert.Equal(0, SmtcSessionSelection.Select(sessions, followAnyPlayer: true));
        Assert.Equal(-1, SmtcSessionSelection.Select(sessions, followAnyPlayer: false));
    }

    [Fact]
    public void Select_FallsBackToMostRecentlyUpdatedPaused()
    {
        var sessions = new[]
        {
            new SmtcSessionInfo(true, true, false, DateTimeOffset.UnixEpoch.AddMinutes(1)),
            new SmtcSessionInfo(true, true, false, DateTimeOffset.UnixEpoch.AddMinutes(5)),
        };
        Assert.Equal(1, SmtcSessionSelection.Select(sessions, followAnyPlayer: false));
    }

    [Fact]
    public void Select_SkipsUnreadableSessions()
    {
        var sessions = new[]
        {
            new SmtcSessionInfo(true, false, true, DateTimeOffset.UnixEpoch.AddHours(1)),
            new SmtcSessionInfo(true, true, false, DateTimeOffset.UnixEpoch),
        };
        Assert.Equal(1, SmtcSessionSelection.Select(sessions, followAnyPlayer: false));
    }

    [Fact]
    public void Select_Empty_ReturnsMinusOne() =>
        Assert.Equal(-1, SmtcSessionSelection.Select(Array.Empty<SmtcSessionInfo>(), followAnyPlayer: true));
}
