using System.ComponentModel;
using System.Globalization;
using System.Windows;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Placement;

namespace FloatingLyrics.App.Overlay;

public sealed partial class OverlayManager
{
    /// <summary>
    /// Starts one line exit. Every configured effect maps to its pure timeline
    /// animation; dust snapshots the last composited frame and hands it to a
    /// dedicated particle surface. The fading entry reserves the line's anchor
    /// until both the line (or dust) surface is gone. Real glass lines keep
    /// the dust exit too: their snapshot is the last glass frame (fill mask +
    /// shell overlay) composited over a representative translucent fill (see
    /// <see cref="GlassDustSnapshot"/>), never a silent swap to Fade.
    /// </summary>
    private void BeginFade(VisibleLine line, bool animate)
    {
        var fadeMs = _config.Current.Animation.FadeOutMs;
        if (_disposed || !animate || fadeMs <= 0)
        {
            line.Surface.Close();
            return;
        }

        if (_fading.ContainsKey(line))
        {
            return;
        }

        var effect = NextExitEffect();

        // Only one dust dissolve can run at a time; each exit builds its own
        // ink-cropped snapshot inside DustExit.Create.
        if (effect == ExitEffect.Dust
            && _fading.Values.Any(fading => fading.Dust is not null))
        {
            effect = ExitEffect.Fade;
        }

        var fading = new FadingLine(line, line.Anchor);

        // The old dust exit collapsed the line's children immediately when
        // system animations were off and never showed the particle window.
        if (effect == ExitEffect.Dust
            && !DustPolicy.ShouldPlayDust(effect, !SystemParameters.ClientAreaAnimation))
        {
            line.Surface.Close();
            return;
        }

        _fading[line] = fading;

        if (effect == ExitEffect.Dust && TryStartDust(fading, fadeMs))
        {
            return;
        }

        line.Timeline.BeginExit(
            effect == ExitEffect.Dust ? ExitEffect.Fade : effect,
            fadeMs,
            _clock.Now);
    }

    /// <summary>Picks one of the selected exit effects at random per line.</summary>
    private ExitEffect NextExitEffect()
    {
        var effects = _config.Current.Animation.ExitEffects;
        return effects is { Count: > 0 }
            ? effects[_random.Next(effects.Count)]
            : _config.Current.Animation.ExitEffect;
    }

    /// <summary>
    /// Starts the particle dissolve from the line's last composited frame. The
    /// per-exit ink-cropped snapshot is created inside
    /// <see cref="DustExit.Create"/>; the dissolve runs on a second layered
    /// surface cropped to the ink plus the old travel padding, and the line
    /// surface closes immediately. Returns false when the exit must fall back
    /// to a plain fade.
    /// </summary>
    private bool TryStartDust(FadingLine fading, int fadeMs)
    {
        var line = fading.Line;
        var dpr = Math.Clamp(line.DpiScale, 1, 2);
        var paddingPixels = (int)Math.Ceiling(DustCropPaddingDip * dpr);

        // The line surface draws straight into its DIB, so the dust exit copies
        // only the ink bounding box out of it; the surface can close
        // immediately and no per-line managed frame stays alive. A glass line
        // has no opaque software frame: its surface holds the white fill mask
        // and the shell overlay, so the frame is first composited over the
        // representative translucent fill (see GlassDustSnapshot).
        var snapshotWidth = line.Surface.PixelWidth;
        var snapshotHeight = line.Surface.PixelHeight;
        var snapshotLength = snapshotWidth * snapshotHeight * 4;
        if (snapshotWidth < 2 || snapshotHeight < 2)
        {
            return false;
        }

        var glyphWidths = line.MotionMode == MotionMode.PerCharacter
            ? line.Plan.Glyphs.Select(glyph => glyph.Bitmap.Width).ToList()
            : null;
        DustExit dust;
        if (line.Surface.Glass is { } glass)
        {
            var overlay = line.Surface.FrameBuffer;
            var mask = glass.MaskBuffer;
            var stride = snapshotWidth * 4;
            if (overlay.Length < snapshotLength || mask.Length < snapshotLength)
            {
                return false;
            }

            var snapshot = GlassDustSnapshot.Compose(
                mask,
                stride,
                overlay,
                stride,
                snapshotWidth,
                snapshotHeight,
                line.Recipe,
                line.FillColor.R,
                line.FillColor.G,
                line.FillColor.B);
            dust = DustExit.Create(
                snapshot,
                snapshotWidth,
                snapshotHeight,
                dpr,
                paddingPixels,
                _random.Next(),
                glyphWidths);
        }
        else
        {
            var linePixels = line.Surface.FrameBuffer;
            if (linePixels.Length < snapshotLength)
            {
                return false;
            }

            dust = DustExit.Create(
                linePixels,
                snapshotWidth,
                snapshotHeight,
                dpr,
                paddingPixels,
                _random.Next(),
                glyphWidths);
        }
        if (dust.ParticleCount == 0)
        {
            dust.Dispose();
            return false;
        }

        LineRenderSurface dustSurface;
        try
        {
            dustSurface = new LineRenderSurface(
                dust.PixelWidth,
                dust.PixelHeight,
                new Win32LayerPresenter(dust.PixelWidth, dust.PixelHeight));
        }
        catch (Win32Exception ex)
        {
            dust.Dispose();
            AppLog.Error(
                $"Dust surface creation failed (Win32 error {ex.NativeErrorCode}); falling back to fade.",
                ex);
            return false;
        }

        dustSurface.PlaceAt(new PixelRect(
            line.Anchor.X + dust.OffsetX,
            line.Anchor.Y + dust.OffsetY,
            dust.PixelWidth,
            dust.PixelHeight));

        var now = _clock.Now;
        line.Timeline.BeginExit(ExitEffect.Dust, fadeMs, now);
        var baseline = line.Timeline.Sample(now, 0);

        fading.Dust = dust;
        fading.DustSurface = dustSurface;
        fading.DustStart = now;
        fading.DustDpr = dpr;
        fading.DustPerCharacter = glyphWidths is not null;
        fading.TextureScale = line.Plan.TextureScale > 0 ? line.Plan.TextureScale : 1;
        fading.GlyphBaseX = baseline.Glyphs.Select(glyph => glyph.OffsetX).ToArray();
        fading.GlyphBaseY = baseline.Glyphs.Select(glyph => glyph.OffsetY).ToArray();
        fading.LineBaseX = baseline.LineOffsetX;
        fading.LineBaseY = baseline.LineOffsetY;
        fading.GlyphShiftX = new double[Math.Max(1, baseline.Glyphs.Length)];
        fading.GlyphShiftY = new double[Math.Max(1, baseline.Glyphs.Length)];

        try
        {
            dust.Render(0, dustSurface.FrameBuffer, dust.PixelWidth, dust.PixelHeight);
            dustSurface.Present(line.StyleOpacity, frameVersion: 0);
            if (_userVisible)
            {
                dustSurface.Show();
            }
        }
        catch (Exception ex)
        {
            // A transient Win32 failure must only drop this exit; the anchor is
            // released by the caller's frame cleanup.
            var win32 = ex as Win32Exception;
            AppLog.Error(
                $"Dust rendering failed (Win32 error {win32?.NativeErrorCode.ToString(CultureInfo.InvariantCulture) ?? "none"}); dropping the dust surface.",
                ex);
            dustSurface.Close();
            dust.Dispose();
            fading.Dust = null;
            fading.DustSurface = null;
            return false;
        }

        // The old dust exit collapsed every line child at dust start; closing
        // the line surface here keeps the snapshot the only live copy.
        line.Surface.Close();
        return true;
    }

    /// <summary>
    /// Advances one dust dissolve, following the line's live ambient motion and
    /// presenting the particle buffer through its own layered surface. Returns
    /// false when the dissolve is over or the surface failed.
    /// </summary>
    private bool TryRenderDust(FadingLine fading, TimeSpan now, double deltaSeconds)
    {
        var dust = fading.Dust;
        var surface = fading.DustSurface;
        if (dust is null || surface is null)
        {
            return false;
        }

        var elapsed = Math.Max(0, (now - fading.DustStart).TotalSeconds);

        // Dust keeps the ambient float/shake running, exactly like the old
        // exit. Sampling here advances the timeline's capped motion step and
        // yields the per-glyph offsets the particles follow.
        var sample = fading.Line.Timeline.Sample(now, deltaSeconds);
        FillDustShift(fading, sample);

        try
        {
            dust.Render(
                elapsed,
                surface.FrameBuffer,
                dust.PixelWidth,
                dust.PixelHeight,
                fading.GlyphShiftX,
                fading.GlyphShiftY);
            surface.Present(fading.Line.StyleOpacity, frameVersion: 0);
        }
        catch (Exception ex)
        {
            var win32 = ex as Win32Exception;
            AppLog.Error(
                $"Dust rendering failed (Win32 error {win32?.NativeErrorCode.ToString(CultureInfo.InvariantCulture) ?? "none"}); dropping the dust surface.",
                ex);
            return false;
        }

        return !dust.Completed(elapsed);
    }

    /// <summary>
    /// Converts the timeline's plane-space motion into device pixels. Whole-line
    /// mode shifts every particle uniformly; per-character mode shifts each
    /// particle by the glyph it was assigned at snapshot time.
    /// </summary>
    private void FillDustShift(FadingLine fading, LineSample sample)
    {
        var scale = fading.DustDpr / (fading.TextureScale > 0 ? fading.TextureScale : 1);
        if (fading.DustPerCharacter)
        {
            var count = Math.Min(
                Math.Min(fading.GlyphBaseX.Length, fading.GlyphShiftX.Length),
                sample.Glyphs.Length);
            for (var i = 0; i < count; i++)
            {
                fading.GlyphShiftX[i] = (sample.Glyphs[i].OffsetX - fading.GlyphBaseX[i]) * scale;
                fading.GlyphShiftY[i] = (sample.Glyphs[i].OffsetY - fading.GlyphBaseY[i]) * scale;
            }

            return;
        }

        fading.GlyphShiftX[0] = (sample.LineOffsetX - fading.LineBaseX) * scale;
        fading.GlyphShiftY[0] = (sample.LineOffsetY - fading.LineBaseY) * scale;
    }

    private void CloseFading(FadingLine fading)
    {
        fading.Line.Surface.Close();
        fading.DustSurface?.Close();
        fading.Dust?.Dispose();
        fading.DustSurface = null;
        fading.Dust = null;
    }

    private void ReleaseFadingSurfaces()
    {
        if (_fading.Count == 0)
        {
            return;
        }

        // A hidden overlay does not tick, so a fade would freeze with its HWND,
        // DIB and glyph references alive. The old hidden window completed and
        // closed, so release the fading surfaces now instead of on resume.
        foreach (var fading in _fading.Values.ToList())
        {
            fading.Line.Timeline.SetMotionEnabled(false);
            CloseFading(fading);
        }

        _fading.Clear();
        RequestReclaimIfIdle("overlay-idle");
    }

    /// <summary>
    /// Bookkeeping for one line that is leaving the screen. A line effect keeps
    /// the line surface alive until its timeline completes; a dust effect closes
    /// it at once and keeps only the particle surface, whose anchor stays
    /// reserved until the dissolve finishes.
    /// </summary>
    private sealed class FadingLine
    {
        public FadingLine(VisibleLine line, PixelRect anchor)
        {
            Line = line;
            Anchor = anchor;
        }

        public VisibleLine Line { get; }

        public PixelRect Anchor { get; }

        public LineRenderSurface? DustSurface { get; set; }

        public DustExit? Dust { get; set; }

        public TimeSpan DustStart { get; set; }

        public double DustDpr { get; set; }

        public bool DustPerCharacter { get; set; }

        public double TextureScale { get; set; } = 1;

        public double[] GlyphBaseX { get; set; } = [];

        public double[] GlyphBaseY { get; set; } = [];

        public double LineBaseX { get; set; }

        public double LineBaseY { get; set; }

        public double[] GlyphShiftX { get; set; } = [];

        public double[] GlyphShiftY { get; set; } = [];
    }
}
