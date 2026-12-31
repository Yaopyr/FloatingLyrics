namespace FloatingLyrics.Core.Netease.MemoryClock;

/// <summary>
/// A loaded module's mapped address range in the target process. Used to
/// verify that resolved references still land inside <c>cloudmusic.dll</c>.
/// </summary>
public readonly record struct MemoryModule(nuint BaseAddress, ulong Size)
{
    public bool Contains(nuint address) =>
        address >= BaseAddress && address < BaseAddress + (nuint)Size;
}
