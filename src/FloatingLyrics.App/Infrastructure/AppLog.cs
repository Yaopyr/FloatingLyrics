using System.Diagnostics;
using System.IO;
using System.Text;

namespace FloatingLyrics.App.Infrastructure;

public static class AppLog
{
    private static readonly object Gate = new();
    private static readonly TimeSpan Retention = TimeSpan.FromDays(7);
    private static bool _oldLogsPruned;

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message, Exception? exception = null) =>
        Write("ERROR", exception is null ? message : $"{message}{Environment.NewLine}{exception}");

    public static void Write(string level, string message)
    {
        try
        {
            var directory = AppPaths.LogsDirectory;
            Directory.CreateDirectory(directory);

            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}";
            var path = Path.Combine(directory, $"app-{DateTime.Now:yyyyMMdd}.log");

            lock (Gate)
            {
                PruneOldLogs(directory);
                File.AppendAllText(path, line, Encoding.UTF8);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Logging must never take the application down.
        }
    }

    private static void PruneOldLogs(string directory)
    {
        if (_oldLogsPruned)
        {
            return;
        }

        _oldLogsPruned = true;
        var cutoff = DateTime.Now - Retention;

        foreach (var file in Directory.EnumerateFiles(directory, "app-*.log"))
        {
            try
            {
                if (File.GetLastWriteTime(file) < cutoff)
                {
                    File.Delete(file);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A file in use stays until the next cleanup.
            }
        }
    }
}

/// <summary>
/// Forwards <see cref="Trace"/> output written by Core assemblies into
/// <see cref="AppLog"/>. The host installs a single instance at startup so
/// network/API warnings reach the on-disk log; <see cref="AppLog"/> itself never
/// writes through <see cref="Trace"/>, so this cannot recurse.
/// </summary>
public sealed class AppLogTraceListener : TraceListener
{
    public override void Write(string? message)
    {
        // Complete lines only: the Trace helpers used by Core call WriteLine,
        // and buffering partial writes would duplicate that output.
    }

    public override void WriteLine(string? message)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            AppLog.Warn(message);
        }
    }
}
