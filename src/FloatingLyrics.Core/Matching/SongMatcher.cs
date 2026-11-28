using System.Text;

namespace FloatingLyrics.Core.Matching;

public static class SongMatcher
{
    private const int MinimumScore = 55;
    private const int ExactTitleScore = 60;
    private const int PartialTitleScore = 35;
    private const int ArtistScore = 25;
    private const int NearDurationScore = 30;
    private const int CloseDurationScore = 15;
    private const int LooseDurationScore = 5;

    private static readonly TimeSpan NearDuration = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan CloseDuration = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LooseDuration = TimeSpan.FromSeconds(10);

    public static SongCandidate? Match(NowPlayingSong now, IEnumerable<SongCandidate> candidates)
    {
        var nowTitle = Normalize(now.Title);
        var nowArtist = Normalize(now.Artist);

        SongCandidate? best = null;
        var bestScore = 0;
        var bestDurationDistance = TimeSpan.MaxValue;

        foreach (var candidate in candidates)
        {
            var score = Score(now, nowTitle, nowArtist, candidate);
            if (score < MinimumScore)
            {
                continue;
            }

            var durationDistance = DurationDistance(now.Duration, candidate.Duration);
            if (best is null
                || score > bestScore
                || (score == bestScore && durationDistance < bestDurationDistance))
            {
                best = candidate;
                bestScore = score;
                bestDurationDistance = durationDistance;
            }
        }

        return best;
    }

    private static int Score(NowPlayingSong now, string nowTitle, string nowArtist, SongCandidate candidate)
    {
        var title = Normalize(candidate.Title);
        var artist = Normalize(candidate.Artist);

        var titleScore = ScoreTitle(nowTitle, title);
        if (titleScore == 0)
        {
            return 0;
        }

        return titleScore
            + ScoreArtist(nowArtist, artist)
            + ScoreDuration(now.Duration, candidate.Duration);
    }

    private static int ScoreTitle(string nowTitle, string candidateTitle)
    {
        if (nowTitle.Length == 0 || candidateTitle.Length == 0)
        {
            return 0;
        }

        if (string.Equals(nowTitle, candidateTitle, StringComparison.Ordinal))
        {
            return ExactTitleScore;
        }

        return IsPartialMatch(nowTitle, candidateTitle) ? PartialTitleScore : 0;
    }

    private static int ScoreArtist(string nowArtist, string candidateArtist)
    {
        if (nowArtist.Length == 0 || candidateArtist.Length == 0)
        {
            return 0;
        }

        return IsPartialMatch(nowArtist, candidateArtist) ? ArtistScore : 0;
    }

    private static int ScoreDuration(TimeSpan nowDuration, TimeSpan candidateDuration)
    {
        if (nowDuration <= TimeSpan.Zero)
        {
            return 0;
        }

        var difference = DurationDistance(nowDuration, candidateDuration);
        if (difference <= NearDuration)
        {
            return NearDurationScore;
        }

        if (difference <= CloseDuration)
        {
            return CloseDurationScore;
        }

        return difference <= LooseDuration ? LooseDurationScore : 0;
    }

    private static TimeSpan DurationDistance(TimeSpan nowDuration, TimeSpan candidateDuration) =>
        nowDuration <= TimeSpan.Zero ? TimeSpan.Zero : (candidateDuration - nowDuration).Duration();

    private static bool IsPartialMatch(string left, string right) =>
        left.Contains(right, StringComparison.Ordinal) || right.Contains(left, StringComparison.Ordinal);

    private static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        // Drop the contents of bracket pairs first so "(Live)" style suffixes do not affect matching.
        var builder = new StringBuilder(text.Length);
        var bracketDepth = 0;
        foreach (var character in text)
        {
            if (character is '(' or '（' or '[' or '【')
            {
                bracketDepth++;
                continue;
            }

            if (character is ')' or '）' or ']' or '】')
            {
                if (bracketDepth > 0)
                {
                    bracketDepth--;
                }

                continue;
            }

            if (bracketDepth > 0 || char.IsWhiteSpace(character))
            {
                continue;
            }

            builder.Append(char.ToLowerInvariant(character));
        }

        return builder.ToString();
    }
}
