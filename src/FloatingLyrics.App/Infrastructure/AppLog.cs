using System.Diagnostics;

namespace FloatingLyrics.App.Infrastructure;

public static class AppLog
{
    private static readonly object Gate = new();
    private static readonly LogFileWriter Writer =
        new(AppPaths.LogsDirectory, AppPaths.LocalLowLogsDirectory);

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message, Exception? exception = null) =>
        Write("ERROR", exception is null ? message : $"{message}{Environment.NewLine}{exception}");

    public static void Write(string level, string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}";
        var fileName = $"app-{DateTime.Now:yyyyMMdd}.log";

        lock (Gate)
        {
            Writer.TryAppend(fileName, line);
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
