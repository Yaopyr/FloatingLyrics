using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows.Media.Media3D;
using FloatingLyrics.App.Infrastructure;

namespace FloatingLyrics.App.Overlay;

public sealed partial class OverlayManager
{
    private static void RenderLine(
        VisibleLine line,
        TimeSpan now,
        double deltaSeconds,
        bool applyParallax = true)
    {
        var sample = line.Timeline.Sample(now, deltaSeconds);

        // The style opacity and the exit fade belong to the whole layer and are
        // applied exactly once by the presenter through SourceConstantAlpha. The
        // compositor must receive a neutral layer opacity, otherwise the fade
        // would be applied a second time and become (1 - t²)². The sample is
        // reused, so the exit factor is saved before the neutral value is set.
        var exitOpacity = sample.Opacity;
        sample.Opacity = 1;

        // Mouse parallax only swaps the projection matrix for this frame; the
        // layout, the baked glyphs and the window size stay untouched. Fading
        // and exit copies keep the line's plain matrix (applyParallax false).
        Matrix3D? planeToWindow = null;
        if (applyParallax && line.Parallax.Active)
        {
            line.Parallax.Advance(deltaSeconds);
            planeToWindow = line.Parallax.PlaneToWindow;
        }

        var stride = line.Surface.PixelWidth * 4;
        if (line.Surface.Glass is { } glass && line.Plan.HasGlassLayers)
        {
            // Real glass lines render the two registered software layers of the
            // frame (white fill mask + shell overlay) and present them through
            // the composition presenter.
            line.Compositor.RenderGlass(
                glass.MaskBuffer,
                stride,
                line.Surface.FrameBuffer,
                stride,
                line.Plan,
                sample,
                line.DpiScale,
                1,
                line.OffsetX,
                line.OffsetY,
                planeToWindow);
        }
        else
        {
            line.Compositor.Render(
                line.Surface.FrameBuffer,
                stride,
                line.Plan,
                sample,
                line.DpiScale,
                1,
                line.OffsetX,
                line.OffsetY,
                planeToWindow);
        }

        line.Surface.Present(
            line.StyleOpacity * exitOpacity,
            line.Timeline.FrameVersion);
    }

    private bool TryRenderLine(
        VisibleLine line,
        TimeSpan now,
        double deltaSeconds,
        bool applyParallax = true)
    {
        try
        {
            RenderLine(line, now, deltaSeconds, applyParallax);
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
            if (line.Surface.Glass is not null)
            {
                // A failing glass path (surface upload, compositor) degrades the
                // whole material once; the changed notification rebuilds the
                // remaining lines with the clean material fallback.
                _materialCapabilities?.ReportGlassFailure("updating a glass line", ex);
            }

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

            // One cursor read per frame serves every parallax line; sample it
            // lazily so a frame with no parallax line never pays for it.
            var cursorSampled = false;
            (int X, int Y)? cursor = null;

            foreach (var line in _frameLines)
            {
                if (line.Parallax.Active)
                {
                    if (!cursorSampled)
                    {
                        cursorSampled = true;
                        cursor = SampleCursor();
                    }

                    if (cursor is { } position)
                    {
                        SetParallaxCursor(line, position);
                    }
                }

                // A line whose animation is at rest, whose pixels are already on
                // screen and whose parallax pose has caught up needs neither a
                // sample nor a composite this frame.
                if (!line.Timeline.HasActiveFrame
                    && !line.Surface.NeedsPresent(line.Timeline.FrameVersion)
                    && !line.Parallax.NeedsFrame)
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
                if (_previewLine.Parallax.Active)
                {
                    if (!cursorSampled)
                    {
                        cursorSampled = true;
                        cursor = SampleCursor();
                    }

                    if (cursor is { } position)
                    {
                        SetParallaxCursor(_previewLine, position);
                    }
                }

                if ((_previewLine.Timeline.HasActiveFrame
                        || _previewLine.Surface.NeedsPresent(_previewLine.Timeline.FrameVersion)
                        || _previewLine.Parallax.NeedsFrame)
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

                    // Fading and exit copies never tilt with the mouse: they
                    // render with the plain layout matrix.
                    var line = fading.Line;
                    if (!TryRenderLine(line, now, deltaSeconds, applyParallax: false)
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
