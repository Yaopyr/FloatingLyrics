namespace FloatingLyrics.Core.Lyrics;

/// <summary>
/// Well-known lyrics provider ids. The <see cref="Known"/> set grows as later
/// provider tickets land (local file, kugou, lrclib); unknown ids are dropped
/// by config normalization rather than being permanently forbidden here.
/// </summary>
public static class LyricsProviderIds
{
    public const string Netease = "netease";
    public const string Qq = "qq";

    public const string Default = Netease;

    public static readonly IReadOnlySet<string> Known =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Netease, Qq };
}
