namespace FloatingLyrics.Core.Matching;

public sealed record NowPlayingSong(string Title, string Artist, TimeSpan Duration);

public sealed record SongCandidate(long Id, string Title, string Artist, TimeSpan Duration);
