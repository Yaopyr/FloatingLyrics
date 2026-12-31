using System.Text;

namespace FloatingLyrics.Core.Netease.MemoryClock;

/// <summary>
/// Pure algorithm that locates the AudioPlayer and Scheduler anchors inside the
/// loaded <c>cloudmusic.dll</c> image and reads the playback fields. All
/// process-specific access goes through <see cref="IMemoryReader"/>; no Win32
/// interop lives here (ADR-0001). Only the AOB byte sequences and field offsets
/// below are treated as interop facts.
/// </summary>
public sealed class NeteaseMemoryReader
{
    private const ushort MachineAmd64 = 0x8664;
    private const ushort MachineI386 = 0x14C;
    private const ushort OptionalMagicPe32Plus = 0x20B;

    // Interop facts: AOB byte sequences ("?" = wildcard).
    private const string AudioPlayerPatternText =
        "48 8D 0D ? ? ? ? E8 ? ? ? ? 48 8D 0D ? ? ? ? E8 ? ? ? ? 90 48 8D 0D ? ? ? ? E8 ? ? ? ? 48 8D 05 ? ? ? ? 48 8D A5 ? ? ? ? 5F 5D C3 CC CC CC CC CC 48 89 4C 24 ? 55 57 48 81 EC ? ? ? ? 48 8D 6C 24 ? 48 8D 7C 24";

    private const string SchedulerPatternText =
        "66 0F 2E 0D ? ? ? ? 7A ? 75 ? 66 0F 2E 15";

    // Interop facts: object field offsets.
    private const int ScheduleProgressOffset = 0x00;
    private const int AudioPlayerDurationOffset = 0xA8;
    private const int AudioPlayerStatusOffset = 0x60;
    private const int AudioPlayerSongInfoOffset = 0x50;

    // MSVC std::string lives at audioPlayInfo + 0x10; size at +0x10, inline
    // buffer when the length is at most 15 bytes.
    private const int StringObjectOffset = 0x10;
    private const int StringSizeOffset = 0x10;
    private const int SsoMaxLength = 15;

    private const double MaxDurationSeconds = 86400;
    private const double PositionToleranceSeconds = 1.0;
    private const long MaxSongIdBytes = 256;

    private static readonly AobPattern AudioPlayerPattern = ParsePattern(AudioPlayerPatternText, instructionLength: 7, disp32Offset: 3);
    private static readonly AobPattern SchedulerPattern = ParsePattern(SchedulerPatternText, instructionLength: 8, disp32Offset: 4);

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

        // Read the whole .text section in one bulk read; the pattern scan runs on
        // the local buffer instead of issuing one remote read per candidate offset.
        if (textSize == 0 || textSize > int.MaxValue)
        {
            return MemoryClockReadResult.Miss(MemoryClockReadOutcome.PatternMiss);
        }

        var text = new byte[(int)textSize];
        if (!_memory.TryReadBytes(textBase, text))
        {
            return MemoryClockReadResult.Miss(MemoryClockReadOutcome.PatternMiss);
        }

        if (!TryResolveAnchor(AudioPlayerPattern, textBase, text, out var audioPlayer))
        {
            return MemoryClockReadResult.Miss(MemoryClockReadOutcome.PatternMiss);
        }

        if (!TryResolveAnchor(SchedulerPattern, textBase, text, out var schedule))
        {
            return MemoryClockReadResult.Miss(MemoryClockReadOutcome.PatternMiss);
        }

        var snapshot = ReadSnapshot(audioPlayer, schedule);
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

    private bool TryResolveAnchor(AobPattern pattern, nuint textBase, byte[] text, out nuint anchor)
    {
        anchor = 0;
        var matches = new List<nuint>();
        var patternLength = pattern.Bytes.Length;

        for (var offset = 0; offset + patternLength <= text.Length; offset++)
        {
            if (!MatchesInBuffer(text, offset, pattern))
            {
                continue;
            }

            matches.Add(textBase + (nuint)offset);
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

        // The RIP-relative target is the static anchor itself; there is no second
        // pointer dereference. Verify the anchor still lands inside the module.
        anchor = match + (nuint)pattern.InstructionLength + (nuint)(nint)disp32;
        return _module.Contains(anchor);
    }

    private static bool MatchesInBuffer(byte[] text, int offset, AobPattern pattern)
    {
        for (var index = 0; index < pattern.Bytes.Length; index++)
        {
            if (pattern.Bytes[index] is byte expected && text[offset + index] != expected)
            {
                return false;
            }
        }

        return true;
    }

    private MemoryClockSnapshot? ReadSnapshot(nuint audioPlayer, nuint schedule)
    {
        if (!TryReadDouble(schedule + ScheduleProgressOffset, out var position))
        {
            return null;
        }

        if (!TryReadDouble(audioPlayer + AudioPlayerDurationOffset, out var duration))
        {
            return null;
        }

        if (!_memory.TryReadInt32(audioPlayer + AudioPlayerStatusOffset, out var status))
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
        var songId = ReadSongId(audioPlayer);
        return new MemoryClockSnapshot(position, duration, status, songId, DateTimeOffset.Now);
    }

    private string ReadSongId(nuint audioObject)
    {
        if (!_memory.TryReadInt64(audioObject + AudioPlayerSongInfoOffset, out var playInfo) || playInfo == 0)
        {
            return string.Empty;
        }

        var stringPointer = (nuint)playInfo + StringObjectOffset;
        if (!TryReadInt64(stringPointer + StringSizeOffset, out var size))
        {
            return string.Empty;
        }

        // Read-back consistency: re-read the length after the first pass.
        if (!TryReadInt64(stringPointer + StringSizeOffset, out var sizeAgain))
        {
            return string.Empty;
        }

        if (size != sizeAgain)
        {
            return string.Empty;
        }

        if (size <= 0 || size > MaxSongIdBytes)
        {
            return string.Empty;
        }

        var bytes = new byte[size];
        if (size <= SsoMaxLength)
        {
            if (!_memory.TryReadBytes(stringPointer, bytes))
            {
                return string.Empty;
            }
        }
        else
        {
            if (!TryReadUInt64(stringPointer, out var pointerRaw) || pointerRaw == 0)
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

    private static AobPattern ParsePattern(string text, int instructionLength, int disp32Offset)
    {
        var tokens = text.Split(' ');
        var bytes = new byte?[tokens.Length];
        for (var index = 0; index < tokens.Length; index++)
        {
            bytes[index] = tokens[index] == "?" ? null : Convert.ToByte(tokens[index], 16);
        }

        return new AobPattern(bytes, instructionLength, disp32Offset);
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

    private bool TryReadInt64(nuint address, out long value) => _memory.TryReadInt64(address, out value);

    private bool TryReadUInt64(nuint address, out ulong value) => _memory.TryReadUInt64(address, out value);

    private bool TryReadDouble(nuint address, out double value) => _memory.TryReadDouble(address, out value);

    private readonly record struct AobPattern(byte?[] Bytes, int InstructionLength, int Disp32Offset);
}
