namespace FloatingLyrics.App.Infrastructure.NeteaseMemory;

/// <summary>
/// Pure classification deciding which read failures advance the memory-clock
/// retry backoff ladder (ADR-0003). Attach and scan failures count; a missing
/// process keeps its short retry loop and a 32-bit client is never punished
/// because it is not read at all.
/// </summary>
internal static class NeteaseBackoffPolicy
{
    /// <summary>True when this read classification records a failure on the backoff ladder.</summary>
    public static bool RecordsFailure(NeteaseMemoryStatus status) =>
        status is NeteaseMemoryStatus.AttachFailed or NeteaseMemoryStatus.ScanFailed;
}
