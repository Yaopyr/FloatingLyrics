namespace FloatingLyrics.Core.Playback;

/// <summary>
/// Produces the sticky track fingerprint: <c>title|artist</c>, without duration.
/// The session hub is the single producer; the lyrics engine and the taskbar
/// widget only consume it.
/// </summary>
public static class TrackFingerprint
{
    public static string Create(string? title, string? artist)
    {
        var trimmedTitle = (title ?? string.Empty).Trim();
        var trimmedArtist = (artist ?? string.Empty).Trim();
        return $"{trimmedTitle}|{trimmedArtist}";
    }
}
