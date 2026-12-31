namespace FloatingLyrics.Core.Lyrics;

/// <summary>
/// Document format of a provider's word-timed lyrics. <see cref="Krc"/> is the
/// KuGou decoded KRC document; both formats feed the shared real-time builder
/// path after their respective parsers convert units to absolute times.
/// </summary>
public enum WordFormat
{
    Yrc,
    Krc,
}
