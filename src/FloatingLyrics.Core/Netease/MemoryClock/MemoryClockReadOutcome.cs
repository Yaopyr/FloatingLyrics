namespace FloatingLyrics.Core.Netease.MemoryClock;

/// <summary>
/// Classification of a memory-clock read attempt. A hit carries a
/// <see cref="MemoryClockSnapshot"/>; every other outcome means no readable
/// snapshot was produced.
/// </summary>
public enum MemoryClockReadOutcome
{
    /// <summary>A readable Scheduler snapshot was produced.</summary>
    Hit,

    /// <summary>The target is a 32-bit client; per ADR-0001 it is not read.</summary>
    ThirtyTwoBit,

    /// <summary>The AOB scan did not yield a unique match, or a resolved reference was invalid.</summary>
    PatternMiss,

    /// <summary>The module image could not be validated as a 64-bit PE32+ image.</summary>
    InvalidModule,
}
