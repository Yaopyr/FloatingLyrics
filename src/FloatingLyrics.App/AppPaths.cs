using System.IO;

namespace FloatingLyrics.App;

public static class AppPaths
{
    public static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "FloatingLyrics");

    public static string ConfigFile => Path.Combine(Root, "config.json");

    public static string LyricsDirectory => Path.Combine(Root, "lyrics");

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
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(LyricsDirectory);
        Directory.CreateDirectory(LogsDirectory);
    }
}
