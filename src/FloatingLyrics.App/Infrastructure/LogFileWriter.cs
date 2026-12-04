using System.IO;
using System.Text;

namespace FloatingLyrics.App.Infrastructure;

/// <summary>
/// Appends log lines to a primary directory and switches to a fallback
/// directory when the primary is not writable. Low-integrity processes cannot
/// write under Roaming AppData, so the fallback (LocalLow) keeps diagnostics
/// available in restricted launch contexts. Callers serialize access.
/// </summary>
internal sealed class LogFileWriter
{
    private static readonly TimeSpan Retention = TimeSpan.FromDays(7);

    private readonly string _fallbackDirectory;
    private readonly HashSet<string> _prunedDirectories = new(StringComparer.OrdinalIgnoreCase);
    private string _activeDirectory;

    public LogFileWriter(string primaryDirectory, string fallbackDirectory)
    {
        _fallbackDirectory = fallbackDirectory;
        _activeDirectory = primaryDirectory;
    }

    public string ActiveDirectory => _activeDirectory;

    public bool TryAppend(string fileName, string line)
    {
        if (TryAppendTo(_activeDirectory, fileName, line, out var permanentFailure))
        {
            return true;
        }

        if (string.Equals(_activeDirectory, _fallbackDirectory, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!TryAppendTo(_fallbackDirectory, fileName, line, out _))
        {
            return false;
        }

        // Only a directory or permission problem (for example a low-integrity
        // process writing under Roaming AppData) moves the writer for the
        // session. A transient sharing violation retries the primary next time.
        if (permanentFailure)
        {
            _activeDirectory = _fallbackDirectory;
        }

        return true;
    }

    private bool TryAppendTo(string directory, string fileName, string line, out bool permanentFailure)
    {
        permanentFailure = false;
        try
        {
            Directory.CreateDirectory(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            permanentFailure = true;
            return false;
        }

        try
        {
            PruneOldLogs(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Retention cleanup is best effort; the line still gets written.
        }

        try
        {
            File.AppendAllText(Path.Combine(directory, fileName), line, Encoding.UTF8);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            permanentFailure = true;
            return false;
        }
        catch (IOException)
        {
            // The file is open elsewhere; try the fallback for this line only.
            return false;
        }
    }

    private void PruneOldLogs(string directory)
    {
        if (!_prunedDirectories.Add(directory))
        {
            return;
        }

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
