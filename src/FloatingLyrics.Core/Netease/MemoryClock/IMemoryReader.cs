namespace FloatingLyrics.Core.Netease.MemoryClock;

/// <summary>
/// Read-only view onto another process's memory. Implementations behind this
/// seam must expose read access only: no memory writes, remote allocations,
/// remote threads or injection (ADR-0001).
/// </summary>
public interface IMemoryReader
{
    /// <summary>Reads <paramref name="destination"/> from <paramref name="address"/>; returns false on any read fault.</summary>
    bool TryReadBytes(nuint address, Span<byte> destination);

    bool TryReadInt32(nuint address, out int value);

    bool TryReadInt64(nuint address, out long value);

    bool TryReadUInt64(nuint address, out ulong value);

    bool TryReadDouble(nuint address, out double value);
}
