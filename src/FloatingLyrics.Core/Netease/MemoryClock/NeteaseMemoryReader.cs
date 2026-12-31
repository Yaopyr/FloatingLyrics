using System.Text;

namespace FloatingLyrics.Core.Netease.MemoryClock;

/// <summary>
/// Pure algorithm that locates the AudioPlayer and Scheduler objects inside the
/// loaded <c>cloudmusic.dll</c> image and reads the playback fields off the
/// Scheduler. All process-specific access goes through <see cref="IMemoryReader"/>;
/// no Win32 interop lives here (ADR-0001). Only the AOB byte sequences and
/// field offsets below are treated as interop facts.
/// </summary>
public sealed class NeteaseMemoryReader
{
    private const ushort MachineAmd64 = 0x8664;
    private const ushort MachineI386 = 0x14C;
    private const ushort OptionalMagicPe32Plus = 0x20B;

    // Interop facts: AOB byte sequences (null = wildcard).
    private static readonly AobPattern AudioPlayerPattern = new(
        new byte?[] { 0x48, 0x8D, 0x0D, null, null, null, null, 0xE8 },
        InstructionLength: 7,
        Disp32Offset: 3);

    private static readonly AobPattern SchedulerPattern = new(
        new byte?[] { 0x66, 0x0F, 0x2E, 0x0D, null, null, null, null, 0x7A, null, 0x75, null, 0x66, 0x0F, 0x2E, 0x15 },
        InstructionLength: 8,
        Disp32Offset: 4);

    // Interop facts: Scheduler field offsets.
    private const int SchedulerProgressOffset = 0x00;
    private const int SchedulerDurationOffset = 0xA8;
    private const int SchedulerStatusOffset = 0x60;
    private const int SchedulerSongIdOffset = 0x50;

    private const double MaxDurationSeconds = 86400;
    private const double PositionToleranceSeconds = 1.0;
    private const ulong MaxSongIdBytes = 256;

    private static readonly UTF8Encoding StrictUtf8 =
        new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly IMemoryReader _memory;
    private readonly MemoryModule _module;

    public NeteaseMemoryReader(IMemoryReader memory, MemoryModule module)
    {
        _memory = memory;
        _module = module;
    }

    public MemoryClockReadResult Read()
    {
        var classification = ValidateModule();
        if (classification is not null)
        {
            return MemoryClockReadResult.Miss(classification.Value);
        }

        if (!TryLocateTextSection(out var textBase, out var textSize))
        {
            return MemoryClockReadResult.Miss(MemoryClockReadOutcome.PatternMiss);
        }

        if (!TryResolveInstance(AudioPlayerPattern, textBase, textSize, out _))
        {
            return MemoryClockReadResult.Miss(MemoryClockReadOutcome.PatternMiss);
        }

        if (!TryResolveInstance(SchedulerPattern, textBase, textSize, out var scheduler))
        {
            return MemoryClockReadResult.Miss(MemoryClockReadOutcome.PatternMiss);
        }

        var snapshot = ReadSnapshot(scheduler);
        return snapshot is null
            ? MemoryClockReadResult.Miss(MemoryClockReadOutcome.PatternMiss)
            : new MemoryClockReadResult(MemoryClockReadOutcome.Hit, snapshot);
    }

    private MemoryClockReadOutcome? ValidateModule()
    {
        Span<byte> mz = stackalloc byte[2];
        if (!_memory.TryReadBytes(_module.BaseAddress, mz))
        {
            return MemoryClockReadOutcome.InvalidModule;
        }

        // "MZ"
        if (mz[0] != 0x4D || mz[1] != 0x5A)
        {
            return MemoryClockReadOutcome.InvalidModule;
        }

        if (!_memory.TryReadInt32(_module.BaseAddress + 0x3C, out var eLfanew))
        {
            return MemoryClockReadOutcome.InvalidModule;
        }

        if (eLfanew <= 0 || eLfanew > 0x10000)
        {
            return MemoryClockReadOutcome.InvalidModule;
        }

        var ntHeaders = _module.BaseAddress + (nuint)eLfanew;
        Span<byte> peSignature = stackalloc byte[4];
        if (!_memory.TryReadBytes(ntHeaders, peSignature))
        {
            return MemoryClockReadOutcome.InvalidModule;
        }

        // "PE\0\0"
        if (peSignature[0] != 0x50 || peSignature[1] != 0x45 || peSignature[2] != 0 || peSignature[3] != 0)
        {
            return MemoryClockReadOutcome.InvalidModule;
        }

        if (!TryReadUInt16(ntHeaders + 4, out var machine))
        {
            return MemoryClockReadOutcome.InvalidModule;
        }

        if (machine == MachineI386)
        {
            return MemoryClockReadOutcome.ThirtyTwoBit;
        }

        if (machine != MachineAmd64)
        {
            return MemoryClockReadOutcome.InvalidModule;
        }

        if (!TryReadUInt16(ntHeaders + 24, out var optionalMagic))
        {
            return MemoryClockReadOutcome.InvalidModule;
        }

        return optionalMagic != OptionalMagicPe32Plus
            ? MemoryClockReadOutcome.InvalidModule
            : null;
    }

    private bool TryLocateTextSection(out nuint textBase, out ulong textSize)
    {
        textBase = 0;
        textSize = 0;

        if (!_memory.TryReadInt32(_module.BaseAddress + 0x3C, out var eLfanew))
        {
            return false;
        }

        var ntHeaders = _module.BaseAddress + (nuint)eLfanew;
        if (!TryReadUInt16(ntHeaders + 6, out var numberOfSections))
        {
            return false;
        }

        if (!TryReadUInt16(ntHeaders + 20, out var sizeOfOptionalHeader))
        {
            return false;
        }

        var sectionTable = ntHeaders + 24 + sizeOfOptionalHeader;
        for (var index = 0; index < numberOfSections; index++)
        {
            var entry = sectionTable + (nuint)(index * 40);
            Span<byte> name = stackalloc byte[8];
            if (!_memory.TryReadBytes(entry, name))
            {
                return false;
            }

            if (!name.SequenceEqual(".text\0\0\0"u8))
            {
                continue;
            }

            if (!TryReadUInt32(entry + 8, out var virtualSize))
            {
                return false;
            }

            if (!TryReadUInt32(entry + 12, out var virtualAddress))
            {
                return false;
            }

            textBase = _module.BaseAddress + (nuint)virtualAddress;
            textSize = virtualSize;
            return true;
        }

        return false;
    }

    private bool TryResolveInstance(AobPattern pattern, nuint textBase, ulong textSize, out nuint instance)
    {
        instance = 0;
        var matches = new List<nuint>();

        for (var offset = 0; offset + pattern.Bytes.Length <= (long)textSize; offset++)
        {
            var address = textBase + (nuint)offset;
            if (!MatchesAt(address, pattern))
            {
                continue;
            }

            matches.Add(address);
            if (matches.Count > 1)
            {
                return false; // Ambiguous: more than one candidate.
            }
        }

        if (matches.Count != 1)
        {
            return false;
        }

        var match = matches[0];
        if (!_memory.TryReadInt32(match + (nuint)pattern.Disp32Offset, out var disp32))
        {
            return false;
        }

        var slot = match + (nuint)pattern.InstructionLength + (nuint)(nint)disp32;
        if (!_module.Contains(slot))
        {
            return false;
        }

        if (!_memory.TryReadUInt64(slot, out var instanceRaw))
        {
            return false;
        }

        if (instanceRaw == 0)
        {
            return false;
        }

        instance = (nuint)instanceRaw;
        return _module.Contains(instance);
    }

    private bool MatchesAt(nuint address, AobPattern pattern)
    {
        Span<byte> bytes = stackalloc byte[16];
        if (!_memory.TryReadBytes(address, bytes[..pattern.Bytes.Length]))
        {
            return false;
        }

        for (var index = 0; index < pattern.Bytes.Length; index++)
        {
            if (pattern.Bytes[index] is byte expected && bytes[index] != expected)
            {
                return false;
            }
        }

        return true;
    }

    private MemoryClockSnapshot? ReadSnapshot(nuint scheduler)
    {
        if (!TryReadDouble(scheduler + SchedulerProgressOffset, out var position))
        {
            return null;
        }

        if (!TryReadDouble(scheduler + SchedulerDurationOffset, out var duration))
        {
            return null;
        }

        if (!_memory.TryReadInt32(scheduler + SchedulerStatusOffset, out var status))
        {
            return null;
        }

        if (!double.IsFinite(position) || !double.IsFinite(duration))
        {
            return null;
        }

        if (duration <= 0 || duration > MaxDurationSeconds)
        {
            return null;
        }

        if (status < 0 || status > 4)
        {
            return null;
        }

        var deviation = position < 0 ? -position : position - duration;
        if (deviation > PositionToleranceSeconds)
        {
            return null;
        }

        position = Math.Clamp(position, 0, duration);
        var songId = ReadSongId(scheduler + SchedulerSongIdOffset);
        return new MemoryClockSnapshot(position, duration, status, songId, DateTimeOffset.Now);
    }

    private string ReadSongId(nuint songIdPointerSlot)
    {
        // The +0x50 slot holds a pointer to the MSVC std::string object.
        if (!TryReadUInt64(songIdPointerSlot, out var stringObjectRaw) || stringObjectRaw == 0)
        {
            return string.Empty;
        }

        var stringAddress = (nuint)stringObjectRaw;
        if (!TryReadUInt64(stringAddress + 0x10, out var size))
        {
            return string.Empty;
        }

        if (!TryReadUInt64(stringAddress + 0x18, out var capacity))
        {
            return string.Empty;
        }

        // Read-back consistency: re-read the size and capacity after the first pass.
        if (!TryReadUInt64(stringAddress + 0x10, out var sizeAgain))
        {
            return string.Empty;
        }

        if (!TryReadUInt64(stringAddress + 0x18, out var capacityAgain))
        {
            return string.Empty;
        }

        if (size != sizeAgain || capacity != capacityAgain)
        {
            return string.Empty;
        }

        if (size == 0 || size > MaxSongIdBytes || size > capacity)
        {
            return string.Empty;
        }

        var bytes = new byte[size];
        if (capacity < 16)
        {
            if (!_memory.TryReadBytes(stringAddress, bytes))
            {
                return string.Empty;
            }
        }
        else
        {
            if (!TryReadUInt64(stringAddress, out var pointerRaw) || pointerRaw == 0)
            {
                return string.Empty;
            }

            if (!_memory.TryReadBytes((nuint)pointerRaw, bytes))
            {
                return string.Empty;
            }
        }

        string text;
        try
        {
            text = StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return string.Empty;
        }

        var underscore = text.IndexOf('_');
        if (underscore >= 0)
        {
            text = text[..underscore];
        }

        return IsValidIdCharset(text) ? text : string.Empty;
    }

    private static bool IsValidIdCharset(string text)
    {
        if (text.Length == 0)
        {
            return false;
        }

        foreach (var character in text)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character != '-')
            {
                return false;
            }
        }

        return true;
    }

    private bool TryReadUInt16(nuint address, out ushort value)
    {
        Span<byte> bytes = stackalloc byte[2];
        value = 0;
        if (!_memory.TryReadBytes(address, bytes))
        {
            return false;
        }

        value = BitConverter.ToUInt16(bytes);
        return true;
    }

    private bool TryReadUInt32(nuint address, out uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        value = 0;
        if (!_memory.TryReadBytes(address, bytes))
        {
            return false;
        }

        value = BitConverter.ToUInt32(bytes);
        return true;
    }

    private bool TryReadUInt64(nuint address, out ulong value) => _memory.TryReadUInt64(address, out value);

    private bool TryReadDouble(nuint address, out double value) => _memory.TryReadDouble(address, out value);

    private readonly record struct AobPattern(byte?[] Bytes, int InstructionLength, int Disp32Offset);
}
