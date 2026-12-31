namespace FloatingLyrics.Core.Lyrics;

/// <summary>
/// Document format of a provider's word-timed lyrics. KRC decoding is not
/// implemented yet; a <see cref="Krc"/> payload is treated as unavailable at
/// the common builder level until the KRC provider lands.
/// </summary>
public enum WordFormat
{
    Yrc,
    Krc,
}
