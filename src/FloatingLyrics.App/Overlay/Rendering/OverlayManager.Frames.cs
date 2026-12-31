using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using FloatingLyrics.App.Infrastructure;

namespace FloatingLyrics.App.Overlay;

public sealed partial class OverlayManager
{
    private static void RenderLine(
        VisibleLine line,
        TimeSpan now,
        double deltaSeconds)
    {
        var sample = line.Timeline.Sample(now, deltaSeconds);

        // The style opacity and the exit fade belong to the whole layer and are
        // applied exactly once by the presenter through SourceConstantAlpha. The
        // compositor must receive a neutral layer opacity, otherwise the fade
        // would be applied a second time and become (1 - t²)². The sample is
        // reused, so the exit factor is saved before the neutral value is set.
        var exitOpacity = sample.Opacity;
        sample.Opacity = 1;
        line.Compositor.Render(
            line.Surface.FrameBuffer,
            line.Surface.PixelWidth * 4,
            line.Plan,
            sample,
            line.DpiScale,
            1,
            line.OffsetX,
            line.OffsetY);
        line.Surface.Present(
            line.StyleOpacity * exitOpacity,
            line.Timeline.FrameVersion);
    }

    /// <summary>
    /// Preview lines have no engine behind them, so their wipe advances by the
    /// wall clock elapsed since the preview line was shown, clamped to its
    /// synthesized line window.
    /// </summary>
    private static TimeSpan? PreviewPosition(VisibleLine line, TimeSpan now)
    {
        if (line.ShownAt is not { } shownAt)
        {
            return null;
        }

        var elapsed = now - shownAt;
        if (elapsed < TimeSpan.Zero)
        {
            elapsed = TimeSpan.Zero;
        }

        if (elapsed > line.Line.End)
        {
            elapsed = line.Line.End;
        }

        return elapsed;
    }

    private bool TryRenderLine(
        VisibleLine line,
        TimeSpan now,
        double deltaSeconds)
    {
        try
        {
            RenderLine(line, now, deltaSeconds);
            return true;
        }
        catch (Exception ex)
        {
            // A transient Win32 failure (topology change, session switch) must
            // only drop this line, never escape the DispatcherTimer callback.
            var win32 = ex as Win32Exception;
            AppLog.Error(
                $"Line rendering failed (Win32 error {win32?.NativeErrorCode.ToString(CultureInfo.InvariantCulture) ?? "none"}); closing the surface.",
                ex);
            line.Surface.Close();
            return false;
        }
    }

    private void OnFrameTick(TimeSpan now, double deltaSeconds)
    {
        if (_disposed)
        {
            return;
        }

        var startTicks = Stopwatch.GetTimestamp();
        try
        {
            _frameLines.Clear();
            foreach (var line in _lines.Values)
            {
                _frameLines.Add(line);
            }

            foreach (var line in _frameLines)
            {
                line.Timeline.SetLineProgress(line.Line, _playbackPositionProvider?.Invoke());

                // A line whose animation is at rest and whose pixels are already on
                // screen needs neither a sample nor a composite this frame.
                if (!line.Timeline.HasActiveFrame
                    && !line.Surface.NeedsPresent(line.Timeline.FrameVersion))
                {
                    continue;
                }

                if (!TryRenderLine(line, now, deltaSeconds))
                {
                    _lines.Remove(line.LineIndex);
                }
            }

            if (_previewLine is not null)
            {
                _previewLine.Timeline.SetLineProgress(
                    _previewLine.Line,
                    PreviewPosition(_previewLine, now));
                if ((_previewLine.Timeline.HasActiveFrame
                        || _previewLine.Surface.NeedsPresent(_previewLine.Timeline.FrameVersion))
                    && !TryRenderLine(_previewLine, now, deltaSeconds))
                {
                    _previewLine = null;
                }
            }

            if (_fading.Count > 0)
            {
                _frameFading.Clear();
                foreach (var fading in _fading.Values)
                {
                    _frameFading.Add(fading);
                }

                foreach (var fading in _frameFading)
                {
                    if (fading.Dust is not null)
                    {
                        if (!TryRenderDust(fading, now, deltaSeconds))
                        {
                            _fading.Remove(fading.Line);
                            CloseFading(fading);
                            RequestReclaimIfIdle("overlay-idle");
                        }

                        continue;
                    }

                    var line = fading.Line;
                    if (!TryRenderLine(line, now, deltaSeconds)
                        || line.Timeline.ExitCompleted(now))
                    {
                        _fading.Remove(line);
                        CloseFading(fading);
                        RequestReclaimIfIdle("overlay-idle");
                    }
                }
            }

            LogGlyphCacheUsage();
            UpdateClockState();
        }
        finally
        {
            // The clock only runs while composition is active, so this samples
            // exactly the load the reclaim guardrail cares about.
            var endTicks = Stopwatch.GetTimestamp();
            _frameTimings.Add((endTicks - startTicks) * 1000.0 / Stopwatch.Frequency, endTicks);
        }
    }

    /// <summary>
    /// Writes the cache's byte estimate at most once a minute, so memory probes
    /// can attribute the overlay footprint without per-frame log noise.
    /// </summary>
    private void LogGlyphCacheUsage()
    {
        var now = DateTime.UtcNow;
        if (now - _lastGlyphCacheLogUtc < GlyphCacheLogInterval)
        {
            return;
        }

        _lastGlyphCacheLogUtc = now;
        AppLog.Info(
            $"Glyph cache estimate {_cache.EstimatedBytes / (1024.0 * 1024.0):F1} MB of {_cache.BudgetBytes / (1024 * 1024)} MB budget."
            + $" Private WS {ProcessMemory.FormatMegabytes(ProcessMemory.GetPrivateWorkingSetBytes())}, "
            + $"private {ProcessMemory.FormatMegabytes(ProcessMemory.GetPrivateBytes())}, "
            + $"handles {ProcessMemory.GetHandleCount()}, lines {_lines.Count}.");
    }
}
