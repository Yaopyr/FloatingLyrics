using System.Text;
using FloatingLyrics.Core.Netease.MemoryClock;

namespace FloatingLyrics.Core.Tests.Netease.MemoryClock;

/// <summary>
/// Builds a synthetic mapped <c>cloudmusic.dll</c> image: fake PE headers, a
/// <c>.text</c> section holding the two AOB matches, a <c>.data</c> section with
/// the static AudioPlayer and Scheduler anchors, the nested play-info object and
/// an MSVC <c>std::string</c>.
/// </summary>
internal sealed class MemoryImageBuilder
{
    public static readonly nuint BaseAddress = unchecked((nuint)0x140000000);
    public const int ImageSize = 0x3000;

    private const int ELfanew = 0x80;
    private const int SectionTable = 0xD8;

    private const int AudioMatchOffset = 0x1100;
    private const int SchedulerMatchOffset = 0x1200;
    private const int AudioAnchorOffset = 0x1400;
    private const int ScheduleAnchorOffset = 0x1480;
    private const int PlayInfoOffset = 0x1700;
    private const int StringObjectOffset = PlayInfoOffset + 0x10;
    private const int HeapStringOffset = 0x1780;

    private static readonly byte?[] AudioPlayerTemplate =
    [
        0x48, 0x8D, 0x0D, null, null, null, null, 0xE8, null, null, null, null,
        0x48, 0x8D, 0x0D, null, null, null, null, 0xE8, null, null, null, null,
        0x90, 0x48, 0x8D, 0x0D, null, null, null, null, 0xE8, null, null, null, null,
        0x48, 0x8D, 0x05, null, null, null, null,
        0x48, 0x8D, 0xA5, null, null, null, null,
        0x5F, 0x5D, 0xC3, 0xCC, 0xCC, 0xCC, 0xCC, 0xCC,
        0x48, 0x89, 0x4C, 0x24, null, 0x55, 0x57, 0x48, 0x81, 0xEC, null, null, null, null,
        0x48, 0x8D, 0x6C, 0x24, null, 0x48, 0x8D, 0x7C, 0x24,
    ];

    public byte[] Image { get; } = new byte[ImageSize];

    public ushort Machine { get; set; } = 0x8664;
    public ushort OptionalMagic { get; set; } = 0x20B;
    public bool WriteMz { get; set; } = true;
    public bool WritePeSignature { get; set; } = true;
    public bool IncludeTextSection { get; set; } = true;
    public bool IncludeAudioPlayerPattern { get; set; } = true;
    public bool IncludeSchedulerPattern { get; set; } = true;

    public nuint? AudioAnchorOverride { get; set; }
    public nuint? ScheduleAnchorOverride { get; set; }

    public double Position { get; set; } = 30;
    public double Duration { get; set; } = 240;
    public int Status { get; set; } = 1;
    public string SongId { get; set; } = "123456";
    public byte[]? SongIdBytesOverride { get; set; }
    public bool SongIdHeap { get; set; }
    public long? PlayInfoOverride { get; set; }

    public ArrayMemory BuildMemory() => new(Image, BaseAddress);

    public MemoryModule BuildModule() => new(BaseAddress, (ulong)ImageSize);

    public NeteaseMemoryReader BuildReader() => new(BuildMemory(), BuildModule());

    public void Build()
    {
        if (WriteMz)
        {
            Image[0] = 0x4D; // 'M'
            Image[1] = 0x5A; // 'Z'
            WriteU32(0x3C, (uint)ELfanew);
        }

        if (WritePeSignature)
        {
            Image[ELfanew] = 0x50; // 'P'
            Image[ELfanew + 1] = 0x45; // 'E'
            Image[ELfanew + 2] = 0;
            Image[ELfanew + 3] = 0;
        }

        var sectionCount = IncludeTextSection ? 2 : 1;
        WriteU16(ELfanew + 4, Machine);
        WriteU16(ELfanew + 6, (ushort)sectionCount);
        WriteU16(ELfanew + 20, 0x40); // SizeOfOptionalHeader
        WriteU16(ELfanew + 24, OptionalMagic);

        if (IncludeTextSection)
        {
            WriteSection(SectionTable, ".text", virtualAddress: 0x1000, virtualSize: 0x400);
            WriteSection(SectionTable + 40, ".data", virtualAddress: 0x1400, virtualSize: 0x400);
        }
        else
        {
            WriteSection(SectionTable, ".data", virtualAddress: 0x1400, virtualSize: 0x400);
        }

        if (IncludeAudioPlayerPattern)
        {
            WriteAudioPattern(AudioMatchOffset, AudioAnchorOverride ?? (BaseAddress + (nuint)AudioAnchorOffset));
        }

        if (IncludeSchedulerPattern)
        {
            var matchAddress = BaseAddress + SchedulerMatchOffset;
            var anchorAddress = ScheduleAnchorOverride ?? (BaseAddress + (nuint)ScheduleAnchorOffset);
            Image[SchedulerMatchOffset] = 0x66;
            Image[SchedulerMatchOffset + 1] = 0x0F;
            Image[SchedulerMatchOffset + 2] = 0x2E;
            Image[SchedulerMatchOffset + 3] = 0x0D;
            WriteInt32(SchedulerMatchOffset + 4, (int)(anchorAddress - (matchAddress + 8)));
            Image[SchedulerMatchOffset + 8] = 0x7A;
            Image[SchedulerMatchOffset + 9] = 0x00;
            Image[SchedulerMatchOffset + 10] = 0x75;
            Image[SchedulerMatchOffset + 11] = 0x00;
            Image[SchedulerMatchOffset + 12] = 0x66;
            Image[SchedulerMatchOffset + 13] = 0x0F;
            Image[SchedulerMatchOffset + 14] = 0x2E;
            Image[SchedulerMatchOffset + 15] = 0x15;
        }

        WriteDouble(ScheduleAnchorOffset, Position);
        WriteDouble(AudioAnchorOffset + 0xA8, Duration);
        WriteInt32(AudioAnchorOffset + 0x60, Status);
        WriteSongId();
    }

    private void WriteAudioPattern(int matchOffset, nuint anchorAddress)
    {
        for (var index = 0; index < AudioPlayerTemplate.Length; index++)
        {
            Image[matchOffset + index] = AudioPlayerTemplate[index] ?? 0;
        }

        var matchAddress = BaseAddress + (nuint)matchOffset;
        WriteInt32(matchOffset + 3, (int)(anchorAddress - (matchAddress + (nuint)7)));
    }

    private void WriteSongId()
    {
        var bytes = SongIdBytesOverride ?? Encoding.UTF8.GetBytes(SongId);
        var playInfo = PlayInfoOverride ?? (long)(BaseAddress + (nuint)PlayInfoOffset);
        WriteInt64(AudioAnchorOffset + 0x50, playInfo);

        if (playInfo == 0)
        {
            return;
        }

        if (SongIdHeap)
        {
            WriteU64(StringObjectOffset, (ulong)(BaseAddress + HeapStringOffset));
            WriteU64(StringObjectOffset + 0x10, (ulong)bytes.Length);
            WriteU64(StringObjectOffset + 0x18, 32);
            bytes.CopyTo(Image, HeapStringOffset);
        }
        else
        {
            WriteU64(StringObjectOffset + 0x10, (ulong)bytes.Length);
            WriteU64(StringObjectOffset + 0x18, 15);
            bytes.CopyTo(Image, StringObjectOffset);
        }
    }

    private void WriteSection(int entryOffset, string name, uint virtualAddress, uint virtualSize)
    {
        var nameBytes = Encoding.ASCII.GetBytes(name);
        Array.Clear(Image, entryOffset, 8);
        nameBytes.CopyTo(Image, entryOffset);
        WriteU32(entryOffset + 8, virtualSize);
        WriteU32(entryOffset + 12, virtualAddress);
    }

    public void WriteU16(int offset, ushort value) => BitConverter.TryWriteBytes(Image.AsSpan(offset, 2), value);

    public void WriteU32(int offset, uint value) => BitConverter.TryWriteBytes(Image.AsSpan(offset, 4), value);

    public void WriteU64(int offset, ulong value) => BitConverter.TryWriteBytes(Image.AsSpan(offset, 8), value);

    public void WriteInt32(int offset, int value) => BitConverter.TryWriteBytes(Image.AsSpan(offset, 4), value);

    public void WriteInt64(int offset, long value) => BitConverter.TryWriteBytes(Image.AsSpan(offset, 8), value);

    public void WriteDouble(int offset, double value) => BitConverter.TryWriteBytes(Image.AsSpan(offset, 8), value);

    public nuint StringAddress => BaseAddress + (nuint)StringObjectOffset;

    public void WriteAudioPatternPublic(int matchOffset, nuint anchorAddress) => WriteAudioPattern(matchOffset, anchorAddress);
}

/// <summary>Reads a synthetic image through the <see cref="IMemoryReader"/> seam.</summary>
internal sealed class ArrayMemory : IMemoryReader
{
    private readonly byte[] _image;
    private readonly nuint _base;

    public ArrayMemory(byte[] image, nuint baseAddress)
    {
        _image = image;
        _base = baseAddress;
    }

    public bool TryReadBytes(nuint address, Span<byte> destination)
    {
        var offset = (long)(address - _base);
        if (offset < 0 || offset + destination.Length > _image.Length)
        {
            return false;
        }

        _image.AsSpan((int)offset, destination.Length).CopyTo(destination);
        return true;
    }

    public bool TryReadInt32(nuint address, out int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        value = 0;
        if (!TryReadBytes(address, bytes))
        {
            return false;
        }

        value = BitConverter.ToInt32(bytes);
        return true;
    }

    public bool TryReadInt64(nuint address, out long value)
    {
        Span<byte> bytes = stackalloc byte[8];
        value = 0;
        if (!TryReadBytes(address, bytes))
        {
            return false;
        }

        value = BitConverter.ToInt64(bytes);
        return true;
    }

    public bool TryReadUInt64(nuint address, out ulong value)
    {
        Span<byte> bytes = stackalloc byte[8];
        value = 0;
        if (!TryReadBytes(address, bytes))
        {
            return false;
        }

        value = BitConverter.ToUInt64(bytes);
        return true;
    }

    public bool TryReadDouble(nuint address, out double value)
    {
        Span<byte> bytes = stackalloc byte[8];
        value = 0;
        if (!TryReadBytes(address, bytes))
        {
            return false;
        }

        value = BitConverter.ToDouble(bytes);
        return true;
    }
}
