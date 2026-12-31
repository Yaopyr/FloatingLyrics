namespace FloatingLyrics.Core.Lyrics;

/// <summary>
/// Well-known lyrics provider ids. The <see cref="Known"/> set grows as later
/// provider tickets land (local file); unknown ids are dropped by config
/// normalization rather than being permanently forbidden here.
/// </summary>
public static class LyricsProviderIds
{
    public const string Netease = "netease";
    public const string Qq = "qq";
    public const string Kugou = "kugou";
    public const string Lrclib = "lrclib";

    public const string Default = Netease;

    /// <summary>
    /// Shipped default provider order: NetEase line/word baseline, KuGou KRC
    /// word upgrade candidate, LRCLIB line-level fallback.
    /// </summary>
    public static readonly IReadOnlyList<string> DefaultIds = [Netease, Kugou, Lrclib];

    public static readonly IReadOnlySet<string> Known =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Netease, Qq, Kugou, Lrclib };
}
