namespace FloatingLyrics.Core.Lyrics;

/// <summary>
/// Well-known lyrics provider ids. The <see cref="Known"/> set grows as later
/// provider tickets land (local file, kugou); unknown ids are dropped by config
/// normalization rather than being permanently forbidden here.
/// </summary>
public static class LyricsProviderIds
{
    public const string Netease = "netease";
    public const string Qq = "qq";
    public const string Lrclib = "lrclib";

    public const string Default = Netease;

    /// <summary>
    /// Shipped default provider order for this ticket. Later tickets add the
    /// local file and kugou sources and settle the final order.
    /// </summary>
    public static readonly IReadOnlyList<string> DefaultIds = [Netease, Lrclib];

    public static readonly IReadOnlySet<string> Known =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Netease, Qq, Lrclib };
}
