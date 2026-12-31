namespace FloatingLyrics.App.Infrastructure.NeteaseMemory;

/// <summary>
/// A discovered <c>cloudmusic.exe</c> candidate. Module presence and bitness are
/// resolved by the session once a handle is available.
/// </summary>
public sealed record NeteaseProcessCandidate(
    int ProcessId,
    bool OwnsBrowserHost,
    DateTimeOffset StartTime);
