using System.Globalization;
using System.Text;

namespace FloatingLyrics.Core.Lyrics.Arbitration;

/// <summary>
/// Outcome of a word-upgrade consistency check. <see cref="Reason"/> is an
/// English diagnostic kept for logs; a rejected upgrade keeps the line-level
/// baseline rather than the word-timed candidate.
/// </summary>
public sealed record ConsistencyCheck(bool Passed, string? Reason);

/// <summary>
/// Pure word-upgrade consistency check (ADR-0007): a word-timed candidate may
/// replace a line-timed baseline only when line counts, normalized text
/// similarity and time alignment all line up. Lines are paired by nearest
/// start time within a ±2 s window; similarity is Levenshtein-based after
/// whitespace/punctuation are stripped and text is lowercased.
/// </summary>
public static class LyricConsistencyChecker
{
    private static readonly TimeSpan PairingWindow = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan TimeAlignTolerance = TimeSpan.FromSeconds(1.5);

    private const int ShortSongLineThreshold = 4;
    private const double ShortSongMinSimilarity = 0.80;
    private const double MinPairingRate = 0.70;
    private const double MinAverageSimilarity = 0.85;
    private const double MinStrongSimilarity = 0.70;
    private const double MinStrongSimilarityRatio = 0.60;
    private const double MinTimeAlignedRatio = 0.70;

    public static ConsistencyCheck Check(LyricDocument baseline, LyricDocument candidate)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(candidate);

        if (candidate.Lines.Count == 0)
        {
            return new ConsistencyCheck(false, "candidate has no parseable lines.");
        }

        var paired = Pair(baseline.Lines, candidate.Lines);

        if (baseline.Lines.Count < ShortSongLineThreshold)
        {
            return CheckShortSong(baseline.Lines.Count, candidate.Lines.Count, paired);
        }

        var countDifference = Math.Abs(baseline.Lines.Count - candidate.Lines.Count);
        var maxCountDifference = Math.Max(2, 0.10 * Math.Max(baseline.Lines.Count, candidate.Lines.Count));
        if (countDifference > maxCountDifference)
        {
            return new ConsistencyCheck(
                false,
                $"line count differs: baseline={baseline.Lines.Count} candidate={candidate.Lines.Count}.");
        }

        var pairingRate = (double)paired.Count / candidate.Lines.Count;
        if (pairingRate < MinPairingRate)
        {
            return new ConsistencyCheck(
                false,
                $"pairing rate {pairingRate.ToString("F2", CultureInfo.InvariantCulture)} < {MinPairingRate.ToString("F2", CultureInfo.InvariantCulture)}.");
        }

        var similarities = paired.Select(p => Similarity(p.Baseline.Text, p.Candidate.Text)).ToList();
        var averageSimilarity = similarities.Average();
        if (averageSimilarity < MinAverageSimilarity)
        {
            return new ConsistencyCheck(
                false,
                $"average similarity {averageSimilarity.ToString("F2", CultureInfo.InvariantCulture)} < {MinAverageSimilarity.ToString("F2", CultureInfo.InvariantCulture)}.");
        }

        var strongRatio = similarities.Count(s => s >= MinStrongSimilarity) / (double)similarities.Count;
        if (strongRatio < MinStrongSimilarityRatio)
        {
            return new ConsistencyCheck(
                false,
                $"only {(strongRatio * 100).ToString("F0", CultureInfo.InvariantCulture)}% paired lines reach similarity {MinStrongSimilarity.ToString("F2", CultureInfo.InvariantCulture)}.");
        }

        var alignedRatio = TimeAlignmentRatio(paired);
        if (alignedRatio < MinTimeAlignedRatio)
        {
            return new ConsistencyCheck(
                false,
                $"time alignment {alignedRatio.ToString("F2", CultureInfo.InvariantCulture)} < {MinTimeAlignedRatio.ToString("F2", CultureInfo.InvariantCulture)} after median offset.");
        }

        return new ConsistencyCheck(true, null);
    }

    private static ConsistencyCheck CheckShortSong(
        int baselineCount,
        int candidateCount,
        IReadOnlyList<PairedLine> paired)
    {
        if (baselineCount != candidateCount || paired.Count != candidateCount)
        {
            return new ConsistencyCheck(
                false,
                $"short song line count differs: baseline={baselineCount} candidate={candidateCount}.");
        }

        var weakest = paired.Select(p => Similarity(p.Baseline.Text, p.Candidate.Text)).Min();
        if (weakest < ShortSongMinSimilarity)
        {
            return new ConsistencyCheck(
                false,
                $"short song weakest similarity {weakest.ToString("F2", CultureInfo.InvariantCulture)} < {ShortSongMinSimilarity.ToString("F2", CultureInfo.InvariantCulture)}.");
        }

        return new ConsistencyCheck(true, null);
    }

    private static List<PairedLine> Pair(IReadOnlyList<LyricLine> baseline, IReadOnlyList<LyricLine> candidate)
    {
        var usedBaseline = new HashSet<int>();
        var paired = new List<PairedLine>();

        foreach (var candidateLine in candidate.OrderBy(line => line.Start))
        {
            var bestIndex = -1;
            var bestDistance = TimeSpan.MaxValue;
            for (var i = 0; i < baseline.Count; i++)
            {
                if (usedBaseline.Contains(i))
                {
                    continue;
                }

                var distance = (baseline[i].Start - candidateLine.Start).Duration();
                if (distance <= PairingWindow && distance < bestDistance)
                {
                    bestIndex = i;
                    bestDistance = distance;
                }
            }

            if (bestIndex >= 0)
            {
                usedBaseline.Add(bestIndex);
                paired.Add(new PairedLine(baseline[bestIndex], candidateLine));
            }
        }

        return paired;
    }

    private static double TimeAlignmentRatio(IReadOnlyList<PairedLine> paired)
    {
        if (paired.Count == 0)
        {
            return 0;
        }

        var deltas = paired
            .Select(p => (p.Candidate.Start - p.Baseline.Start).TotalMilliseconds)
            .OrderBy(value => value)
            .ToList();
        var median = deltas[deltas.Count / 2];
        var tolerance = TimeAlignTolerance.TotalMilliseconds;
        var aligned = deltas.Count(delta => Math.Abs(delta - median) <= tolerance);
        return aligned / (double)deltas.Count;
    }

    private static double Similarity(string baselineText, string candidateText)
    {
        var baseline = Normalize(baselineText);
        var candidate = Normalize(candidateText);
        if (baseline.Length == 0 && candidate.Length == 0)
        {
            return 1.0;
        }

        if (baseline.Length == 0 || candidate.Length == 0)
        {
            return 0.0;
        }

        var distance = Levenshtein(baseline, candidate);
        return 1.0 - (double)distance / Math.Max(baseline.Length, candidate.Length);
    }

    private static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (char.IsWhiteSpace(character) || char.IsPunctuation(character) || char.IsSymbol(character))
            {
                continue;
            }

            builder.Append(char.ToLowerInvariant(character));
        }

        return builder.ToString();
    }

    private static int Levenshtein(string a, string b)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            previous[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(
                    Math.Min(current[j - 1] + 1, previous[j] + 1),
                    previous[j - 1] + cost);
            }

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }

    private sealed record PairedLine(LyricLine Baseline, LyricLine Candidate);
}
