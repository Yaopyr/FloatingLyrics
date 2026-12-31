using FloatingLyrics.Core.Netease.MemoryClock;

namespace FloatingLyrics.App.Infrastructure.NeteaseMemory;

/// <summary>
/// Classification of one NetEase memory-clock read attempt at the App shell.
/// </summary>
public enum NeteaseMemoryStatus
{
    /// <summary>A readable snapshot was produced.</summary>
    Hit,

    /// <summary>No cloudmusic process was found.</summary>
    ProcessNotFound,

    /// <summary>The client is 32-bit and is not read (ADR-0001).</summary>
    ThirtyTwoBit,

    /// <summary>The process handle could not be opened.</summary>
    AttachFailed,

    /// <summary>Module location or AOB scan failed; the backoff ladder applies.</summary>
    ScanFailed,
}

/// <summary>The shell-level result: classification, snapshot on a hit, a human-readable detail and an English diagnostic reason code.</summary>
public sealed record NeteaseMemoryReadResult(
    NeteaseMemoryStatus Status,
    MemoryClockSnapshot? Snapshot,
    string Detail,
    string Reason = "");
