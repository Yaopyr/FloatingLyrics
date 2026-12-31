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
    }

    [Fact]
    public void Reader_Misses_When_SchedulerPatternIsAbsent()
    {
        var builder = new MemoryImageBuilder { IncludeSchedulerPattern = false };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.PatternMiss, result.Outcome);
    }

    [Fact]
    public void Reader_Misses_When_AudioPlayerPatternIsAmbiguous()
    {
        var builder = new MemoryImageBuilder();
        builder.Build();

        // A second AudioPlayer match inside .text, at 0x1180.
        var secondMatch = MemoryImageBuilder.BaseAddress + 0x1180;
        builder.Image[0x1180] = 0x48;
        builder.Image[0x1181] = 0x8D;
        builder.Image[0x1182] = 0x0D;
        BitConverter.TryWriteBytes(builder.Image.AsSpan(0x1183, 4), (int)(MemoryImageBuilder.BaseAddress + 0x1400 - (secondMatch + 7)));
        builder.Image[0x1187] = 0xE8;

        var result = builder.BuildReader().Read();

        Assert.Equal(MemoryClockReadOutcome.PatternMiss, result.Outcome);
    }

    [Fact]
    public void Reader_Misses_When_ResolvedSlot_IsOutsideModule()
    {
        var builder = new MemoryImageBuilder
        {
            AudioSlotOverride = MemoryImageBuilder.BaseAddress - 0x1000,
            SchedulerSlotOverride = MemoryImageBuilder.BaseAddress - 0x1000,
        };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.PatternMiss, result.Outcome);
    }

    [Fact]
    public void Reader_Misses_When_InstancePointer_IsNull()
    {
        var builder = new MemoryImageBuilder
        {
            AudioInstanceOverride = 0,
            SchedulerInstanceOverride = 0,
        };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.PatternMiss, result.Outcome);
    }

    [Fact]
    public void Reader_Misses_When_Instance_IsOutsideModule()
    {
        var builder = new MemoryImageBuilder
        {
            AudioInstanceOverride = (ulong)(MemoryImageBuilder.BaseAddress + 0x100000),
            SchedulerInstanceOverride = (ulong)(MemoryImageBuilder.BaseAddress + 0x100000),
        };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.PatternMiss, result.Outcome);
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
        var builder = new MemoryImageBuilder { SongId = "987654", SongIdHeap = true };

        var result = BuildReader(builder).Read();

        Assert.Equal(MemoryClockReadOutcome.Hit, result.Outcome);
        Assert.Equal("987654", result.Snapshot!.SongId);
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
    public void SongId_ReadBackMismatch_ReturnsEmpty()
    {
        var builder = new MemoryImageBuilder();
        builder.Build();

        // The second consistency read observes a different size, so the id is dropped.
        builder.WriteU64(0x1710, 99);

        var result = builder.BuildReader().Read();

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
}
