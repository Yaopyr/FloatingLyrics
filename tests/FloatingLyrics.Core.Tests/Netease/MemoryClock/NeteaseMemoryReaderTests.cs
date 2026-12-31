using FloatingLyrics.Core.Netease.MemoryClock;

namespace FloatingLyrics.Core.Tests.Netease.MemoryClock;

public class NeteaseMemoryReaderTests
{
    private static NeteaseMemoryReader BuildReader(MemoryImageBuilder builder)
    {
        builder.Build();
        return builder.BuildReader();
    }

    [Fact]
    public void Reader_Rejects_MissingMz()
    {
        var builder = new MemoryImageBuilder { WriteMz = false };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.InvalidModule, result.Outcome);
        Assert.Equal("module-mz", result.Reason);
        Assert.Null(result.Snapshot);
    }

    [Fact]
    public void Reader_Rejects_MissingPeSignature()
    {
        var builder = new MemoryImageBuilder { WritePeSignature = false };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.InvalidModule, result.Outcome);
    }

    [Fact]
    public void Reader_Classifies_32BitMachine_WithoutReading()
    {
        var builder = new MemoryImageBuilder { Machine = 0x14C };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.ThirtyTwoBit, result.Outcome);
        Assert.Equal("thirty-two-bit", result.Reason);
        Assert.Null(result.Snapshot);
    }

    [Fact]
    public void Reader_Rejects_Pe32OptionalMagic()
    {
        var builder = new MemoryImageBuilder { OptionalMagic = 0x10B };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.InvalidModule, result.Outcome);
    }

    [Fact]
    public void Reader_Rejects_UnknownMachine()
    {
        var builder = new MemoryImageBuilder { Machine = 0x14D };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.InvalidModule, result.Outcome);
    }

    [Fact]
    public void Reader_Misses_When_TextSectionIsAbsent()
    {
        var builder = new MemoryImageBuilder { IncludeTextSection = false };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.PatternMiss, result.Outcome);
    }

    [Fact]
    public void Reader_Misses_When_NoPatternMatches()
    {
        var builder = new MemoryImageBuilder
        {
            IncludeAudioPlayerPattern = false,
            IncludeSchedulerPattern = false,
        };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.PatternMiss, result.Outcome);
        Assert.Equal("audio-player-no-match", result.Reason);
    }

    [Fact]
    public void Reader_Misses_When_SchedulerPatternIsAbsent()
    {
        var builder = new MemoryImageBuilder { IncludeSchedulerPattern = false };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.PatternMiss, result.Outcome);
        Assert.Equal("scheduler-no-match", result.Reason);
    }

    [Fact]
    public void Reader_Misses_When_AudioPlayerPatternIsAmbiguous()
    {
        var builder = new MemoryImageBuilder();
        builder.Build();

        // A second AudioPlayer match inside .text, at 0x1180.
        builder.WriteAudioPatternPublic(0x1180, MemoryImageBuilder.BaseAddress + 0x1400);

        var result = builder.BuildReader().Read();

        Assert.Equal(MemoryClockReadOutcome.PatternMiss, result.Outcome);
        Assert.Equal("audio-player-ambiguous", result.Reason);
    }

    [Fact]
    public void Reader_Misses_When_ResolvedAudioAnchor_IsOutsideModule()
    {
        var builder = new MemoryImageBuilder
        {
            AudioAnchorOverride = MemoryImageBuilder.BaseAddress - 0x1000,
        };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.PatternMiss, result.Outcome);
    }

    [Fact]
    public void Reader_Misses_When_ResolvedScheduleAnchor_IsOutsideModule()
    {
        var builder = new MemoryImageBuilder
        {
            ScheduleAnchorOverride = MemoryImageBuilder.BaseAddress - 0x1000,
        };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.PatternMiss, result.Outcome);
    }

    [Fact]
    public void Reader_DropsId_When_PlayInfoPointer_IsNull()
    {
        var builder = new MemoryImageBuilder { PlayInfoOverride = 0 };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.Hit, result.Outcome);
        Assert.Equal(string.Empty, result.Snapshot!.SongId);
    }

    [Fact]
    public void Reader_Hits_And_Reads_SchedulerFields()
    {
        var builder = new MemoryImageBuilder();

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.Hit, result.Outcome);
        Assert.NotNull(result.Snapshot);
        Assert.Equal(30, result.Snapshot!.PositionSeconds, 6);
        Assert.Equal(240, result.Snapshot.DurationSeconds, 6);
        Assert.Equal(1, result.Snapshot.Status);
        Assert.Equal("123456", result.Snapshot.SongId);
        Assert.True(result.Snapshot.IsPlaying);
    }

    [Fact]
    public void SongId_HeapAllocatedString_IsRead()
    {
        var builder = new MemoryImageBuilder { SongId = "1234567890123456", SongIdHeap = true };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.Hit, result.Outcome);
        Assert.Equal("1234567890123456", result.Snapshot!.SongId);
    }

    [Fact]
    public void SongId_Strips_UnderscoreLeadingSegment()
    {
        var builder = new MemoryImageBuilder { SongId = "123456_internal" };

        var result = BuildReader(builder).Read();

        Assert.Equal("123456", result.Snapshot!.SongId);
    }

    [Fact]
    public void SongId_InvalidUtf8_ReturnsEmpty_WithoutDiscardingSnapshot()
    {
        var builder = new MemoryImageBuilder { SongIdBytesOverride = [0xFF, 0xFE] };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.Hit, result.Outcome);
        Assert.Equal(string.Empty, result.Snapshot!.SongId);
    }

    [Fact]
    public void SongId_InvalidCharset_ReturnsEmpty()
    {
        var builder = new MemoryImageBuilder { SongId = "ab cd" };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.Hit, result.Outcome);
        Assert.Equal(string.Empty, result.Snapshot!.SongId);
    }

    [Fact]
    public void SongId_ReadBackFailure_ReturnsEmpty()
    {
        var builder = new MemoryImageBuilder();
        builder.Build();

        // The second consistency read faults, so the id is dropped but the snapshot survives.
        var sizeAddress = builder.StringAddress + 0x10;
        var memory = new FaultingSecondReadMemory(builder.BuildMemory(), sizeAddress);
        var reader = new NeteaseMemoryReader(memory, builder.BuildModule());

        var result = reader.Read();

        Assert.Equal(MemoryClockReadOutcome.Hit, result.Outcome);
        Assert.Equal(string.Empty, result.Snapshot!.SongId);
    }

    [Fact]
    public void SongId_EmptyString_ReturnsEmpty()
    {
        var builder = new MemoryImageBuilder { SongId = "" };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.Hit, result.Outcome);
        Assert.Equal(string.Empty, result.Snapshot!.SongId);
    }

    [Fact]
    public void BadRead_NonFinitePosition_IsRejected()
    {
        var builder = new MemoryImageBuilder { Position = double.NaN };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.PatternMiss, result.Outcome);
    }

    [Fact]
    public void BadRead_NonFiniteDuration_IsRejected()
    {
        var builder = new MemoryImageBuilder { Duration = double.PositiveInfinity };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.PatternMiss, result.Outcome);
    }

    [Fact]
    public void BadRead_DurationZero_IsRejected()
    {
        var builder = new MemoryImageBuilder { Duration = 0 };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.PatternMiss, result.Outcome);
    }

    [Fact]
    public void BadRead_DurationTooLarge_IsRejected()
    {
        var builder = new MemoryImageBuilder { Duration = 90000 };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.PatternMiss, result.Outcome);
    }

    [Fact]
    public void BadRead_StatusAboveRange_IsRejected()
    {
        var builder = new MemoryImageBuilder { Status = 5 };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.PatternMiss, result.Outcome);
    }

    [Fact]
    public void BadRead_StatusNegative_IsRejected()
    {
        var builder = new MemoryImageBuilder { Status = -1 };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.PatternMiss, result.Outcome);
    }

    [Fact]
    public void BadRead_PositionFarBehind_IsRejected()
    {
        var builder = new MemoryImageBuilder { Position = -2 };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.PatternMiss, result.Outcome);
    }

    [Fact]
    public void BadRead_PositionFarAhead_IsRejected()
    {
        var builder = new MemoryImageBuilder { Position = 242 };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.PatternMiss, result.Outcome);
    }

    [Fact]
    public void BadRead_PositionBehindWithinTolerance_IsClampedToStart()
    {
        var builder = new MemoryImageBuilder { Position = -0.5 };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.Hit, result.Outcome);
        Assert.Equal(0, result.Snapshot!.PositionSeconds, 6);
    }

    [Fact]
    public void BadRead_PositionAheadWithinTolerance_IsClampedToDuration()
    {
        var builder = new MemoryImageBuilder { Position = 240.5 };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.Hit, result.Outcome);
        Assert.Equal(240, result.Snapshot!.PositionSeconds, 6);
    }

    [Fact]
    public void Status_OtherValues_AreAcceptedAsNonPlaying()
    {
        var builder = new MemoryImageBuilder { Status = 3 };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.Hit, result.Outcome);
        Assert.Equal(3, result.Snapshot!.Status);
        Assert.False(result.Snapshot.IsPlaying);
    }

    private sealed class FaultingSecondReadMemory(IMemoryReader inner, nuint faultAddress) : IMemoryReader
    {
        private int _readCount;

        public bool TryReadBytes(nuint address, Span<byte> destination) => inner.TryReadBytes(address, destination);

        public bool TryReadInt32(nuint address, out int value) => inner.TryReadInt32(address, out value);

        public bool TryReadInt64(nuint address, out long value)
        {
            if (address == faultAddress)
            {
                _readCount++;
                if (_readCount == 2)
                {
                    value = 0;
                    return false;
                }
            }

            return inner.TryReadInt64(address, out value);
        }

        public bool TryReadUInt64(nuint address, out ulong value) => inner.TryReadUInt64(address, out value);

        public bool TryReadDouble(nuint address, out double value) => inner.TryReadDouble(address, out value);
    }
}
