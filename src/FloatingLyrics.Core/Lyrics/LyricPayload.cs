namespace FloatingLyrics.Core.Lyrics;

/// <summary>
/// Lyrics payload returned by a provider. <see cref="WordLyrics"/> is the
/// word-timed document in <see cref="WordFormat"/>; it is null when only
/// line-level lyrics are available. <see cref="Romalrc"/> (romanization text)
/// is preserved by the provider but is not rendered yet.
/// </summary>
public sealed record LyricPayload(
    string? Lrc,
    string? TranslationLrc,
    string? WordLyrics,
    WordFormat WordFormat = WordFormat.Yrc,
    string? Romalrc = null);
