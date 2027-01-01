using System.IO;
using FloatingLyrics.App.Infrastructure;

namespace FloatingLyrics.App;

public static class AppPaths
{
    public static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "FloatingLyrics");

    public static string ConfigFile => Path.Combine(Root, "config.json");

    public static string LyricsDirectory => Path.Combine(Root, "lyrics");

    /// <summary>
    /// Directory where users drop local <c>.lrc</c>/<c>.yrc</c>/<c>.krc</c>
    /// files. The directory may not exist yet; the local provider treats a
    /// missing directory as having no lyrics rather than failing.
    /// </summary>
    public static string LocalLyricsDirectory => Path.Combine(Root, "local-lyrics");

    public static string SongMatchCacheFile => Path.Combine(Root, "song-matches.json");

    public static string UpdateStateFile => Path.Combine(Root, "update-state.json");

    public static string LogsDirectory => Path.Combine(Root, "logs");

    /// <summary>
    /// Low-integrity processes cannot write under Roaming AppData. LocalLow
    /// stays writable and is where the log writer falls back.
    /// </summary>
    public static string LocalLowLogsDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "AppData",
        "LocalLow",
        "FloatingLyrics",
        "logs");

    public static void EnsureCreated()
    {
        TryCreateDirectory(Root);
        TryCreateDirectory(LyricsDirectory);
        TryCreateDirectory(LogsDirectory);
    }

    /// <summary>
    /// Creates one directory, tolerating restricted environments where the
    /// Roaming profile is not writable (logs then fall back to LocalLow).
    /// </summary>
    internal static bool TryCreateDirectory(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"Directory could not be created: {path} ({ex.Message})");
            return false;
        }
    }
}
