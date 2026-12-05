using System.Diagnostics;
using FloatingLyrics.App.Overlay.Rendering;

namespace FloatingLyrics.App.Tests.Overlay;

public class FrameTimingRecorderTests
{
    private static readonly long Second = Stopwatch.Frequency;

    [Fact]
    public void Snapshot_AveragesAndMaxWithinWindow()
    {
        var recorder = new FrameTimingRecorder();
        recorder.Add(2, 10 * Second);
        recorder.Add(6, 20 * Second);
        recorder.Add(4, 30 * Second);

        var timing = recorder.Snapshot(31 * Second);

        Assert.Equal(3, timing.Count);
        Assert.Equal(4, timing.AverageMs, precision: 6);
        Assert.Equal(6, timing.MaxMs, precision: 6);
    }

    [Fact]
    public void Snapshot_PrunesSamplesOlderThanSixtySeconds()
    {
        var recorder = new FrameTimingRecorder();
        recorder.Add(100, 0);
        recorder.Add(2, 61 * Second);

        var timing = recorder.Snapshot(61 * Second);

        Assert.Equal(1, timing.Count);
        Assert.Equal(2, timing.AverageMs, precision: 6);
        Assert.Equal(2, timing.MaxMs, precision: 6);
    }

    [Fact]
    public void Add_PrunesOldSamplesWithoutWaitingForSnapshot()
    {
        var recorder = new FrameTimingRecorder();
        recorder.Add(1, 0);
        recorder.Add(1, 61 * Second);

        Assert.Equal(1, recorder.Snapshot(61 * Second).Count);
    }

    [Fact]
    public void Snapshot_EmptyWindow_ReturnsZeroCount()
    {
        var timing = new FrameTimingRecorder().Snapshot(0);

        Assert.Equal(0, timing.Count);
        Assert.Equal(0, timing.AverageMs, precision: 6);
        Assert.Equal(0, timing.MaxMs, precision: 6);
    }
}
