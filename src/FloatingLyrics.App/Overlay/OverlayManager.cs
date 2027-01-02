using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using FloatingLyrics.App.Audio;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Cover;
using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Materials;
using FloatingLyrics.Core.Placement;
using Color = System.Windows.Media.Color;

namespace FloatingLyrics.App.Overlay;

/// <summary>
/// Owns one window-free render surface per visible lyric line, turns scheduler
/// events into per-unit pop animations, and keeps every surface inside a
/// configured monitor work area. A shared <see cref="OverlayFrameClock"/> samples
/// the pure timelines and submits the composited frames; it also applies the user
/// visibility state and adapts to display topology changes. While a fullscreen app
/// is active a separate one-second timer re-asserts every live surface's topmost
/// position without activating or revealing anything.
/// </summary>
public sealed partial class OverlayManager : IDisposable
{
    private const string SeedVariable = "FL_DETERMINISTIC_SEED";
    private static readonly TimeSpan GlyphCacheLogInterval = TimeSpan.FromSeconds(60);

    // The dust overlay reaches this far past the line window on every side so
    // the particles can disperse without being clipped.
    private const double DustMarginDip = 180;

    // The dust buffer is cropped to the ink bounding box. Expanding it by the
    // window padding plus the old margin keeps at least the old distance from
    // any ink pixel to the buffer edge, which covers the particle travel.
    private const double DustCropPaddingDip = LinePreparation.WindowPadding + DustMarginDip;

    private readonly MonitorService _monitors;
    private readonly GlyphBitmapCache _cache;
    private readonly ConfigService _config;
    private readonly TextMeasurer _measurer = new();
    private readonly OverlayFrameClock _clock = new();
    private readonly MusicEnergyService _musicEnergy = new();
    private readonly Random _random;
    private readonly Dictionary<int, VisibleLine> _lines = new();
    private readonly Dictionary<VisibleLine, FadingLine> _fading = new();
    private readonly List<VisibleLine> _frameLines = [];
    private readonly List<FadingLine> _frameFading = [];
    private readonly List<DispatcherTimer> _previewTimers = new();
    private readonly DispatcherTimer _monitorRefreshTimer;
    private readonly DispatcherTimer _reclaimTimer;
    private readonly DispatcherTimer _topmostTimer;
    private readonly DispatcherTimer _parallaxPollTimer;
    private readonly Func<(int X, int Y)?> _cursorSource;
    private readonly FrameTimingRecorder _frameTimings = new();
    private readonly Dispatcher _dispatcher;
    private readonly MaterialCapabilityService? _materialCapabilities;
    private VisibleLine? _previewLine;
    private CoverPalette? _coverPalette;
    private string _glyphFontFamily;
    private string _glyphWeight;
    private string _displayDpiSignature;
    private DateTime _lastGlyphCacheLogUtc = DateTime.MinValue;
    private string? _reclaimReason;
    private int _reclaimRunning;
    private FrameTiming _reclaimBeforeTiming;
    private bool _reclaimHadVisibleContent;
    private volatile bool _trimDuringPlaybackDisabled;
    private bool _userVisible = true;
    private bool _playbackActive;
    private bool _disposed;

    public OverlayManager(
        MonitorService monitors,
        GlyphBitmapCache cache,
        ConfigService config,
        Func<(int X, int Y)?>? cursorSource = null,
        MaterialCapabilityService? materialCapabilities = null)
    {
        _monitors = monitors ?? throw new ArgumentNullException(nameof(monitors));
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _dispatcher = Dispatcher.CurrentDispatcher;
        _cursorSource = cursorSource ?? CursorSampler.TryGetCursor;
        _materialCapabilities = materialCapabilities;
        if (_materialCapabilities is not null)
        {
            _materialCapabilities.Changed += OnMaterialCapabilitiesChanged;
        }

        _random = CreateRandom();

        // Baselines so the first style refresh or display notification does not
        // discard a cache that already matches the active environment.
        var appearance = _config.Current.Appearance;
        _glyphFontFamily = appearance.FontFamily;
        _glyphWeight = appearance.FontWeight;
        _displayDpiSignature = BuildDpiSignature(_monitors.GetMonitors());

        _monitorRefreshTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(300),
        };
        _monitorRefreshTimer.Tick += OnMonitorRefreshTick;
        _monitors.Changed += OnMonitorsChanged;

        // One-shot debounce: every lifecycle request restarts it, so bursts
        // (fade-out completion, settings close) coalesce into one reclaim.
        _reclaimTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(2),
        };
        _reclaimTimer.Tick += OnReclaimTick;

        // Independent from the 16 ms frame clock: the window must be pushed back
        // to the top layer even while a static line is not being re-rendered.
        _topmostTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _topmostTimer.Tick += OnTopmostTick;

        // Cheap wake-up for mouse parallax: the 16 ms frame clock only runs
        // while a pose still has to move, so this slow poll notices when the
        // cursor enters a line's influence radius (or moves again) and restarts
        // it. It only reads the cursor while the switch is on and a line is
        // actually visible; see UpdateParallaxPolling.
        _parallaxPollTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(60),
        };
        _parallaxPollTimer.Tick += OnParallaxPollTick;

        _clock.Tick += OnFrameTick;
    }

    public void Handle(LyricEvent evt, LyricDocument document)
    {
        if (_disposed)
        {
            return;
        }

        switch (evt.Kind)
        {
            case LyricEventKind.Reset:
                ClearAll(animate: false);
                break;
            case LyricEventKind.LineShown:
                ShowLine(evt.LineIndex, document, evt.Animate);
                break;
            case LyricEventKind.UnitShown:
                ShowUnit(evt.LineIndex, evt.UnitIndex, evt.Animate);
                break;
            case LyricEventKind.LineHidden:
                HideLine(evt.LineIndex);
                break;
        }

        UpdateMusicReactiveState();
    }

    public void ClearAll(bool animate = true)
    {
        if (_disposed)
        {
            return;
        }

        StopPreviewTimers();

        if (_previewLine is not null)
        {
            var preview = _previewLine;
            _previewLine = null;
            preview.Timeline.SetMotionEnabled(false);
            BeginFade(preview, animate);
        }

        if (!animate)
        {
            foreach (var leaving in _fading.Values.ToList())
            {
                CloseFading(leaving);
            }

            _fading.Clear();
        }

        var fading = _lines.Values.ToList();
        _lines.Clear();
        foreach (var line in fading)
        {
            BeginFade(line, animate);
        }

        UpdateClockState();
        UpdateMusicReactiveState();
        RequestReclaimIfIdle("lyrics-reset");
    }

    public bool IsUserVisible => _userVisible;

    public void SetUserVisible(bool visible)
    {
        if (_disposed || _userVisible == visible)
        {
            return;
        }

        _userVisible = visible;
        ApplyVisibilityToAll();
        UpdateMusicReactiveState();
    }

    /// <summary>
    /// Reports whether lyrics playback is live. Music capture is only kept on
    /// while the feature is enabled, the overlay is visible, lyrics are on
    /// screen and playback is active.
    /// </summary>
    public void SetPlaybackActive(bool active)
    {
        if (_disposed || _playbackActive == active)
        {
            return;
        }

        _playbackActive = active;
        UpdateMusicReactiveState();
    }

    private void UpdateMusicReactiveState()
    {
        if (_disposed)
        {
            return;
        }

        var animation = _config.Current.Animation;
        var hasLyrics = _lines.Count > 0 || _previewLine is not null;
        _musicEnergy.SetActive(MusicReactivePolicy.ShouldCapture(
            animation.MusicReactiveEnabled,
            _userVisible,
            hasLyrics,
            _playbackActive));
    }

    /// <summary>
    /// Marks whether a fullscreen app is active. Lyrics stay visible in both
    /// states; while active, every live surface is re-asserted topmost once per
    /// second so the fullscreen window cannot sink it.
    /// </summary>
    public void SetFullscreenActive(bool active)
    {
        if (_disposed)
        {
            return;
        }

        if (active)
        {
            _topmostTimer.Start();
        }
        else
        {
            _topmostTimer.Stop();
        }

        BringSurfacesToTop();
    }

    private void OnTopmostTick(object? sender, EventArgs e) => BringSurfacesToTop();

    /// <summary>
    /// Re-asserts topmost on every surface that is currently on screen. Hidden
    /// (user-invisible) surfaces are skipped so they are never shown again.
    /// </summary>
    private void BringSurfacesToTop()
    {
        if (_disposed || !_userVisible)
        {
            return;
        }

        foreach (var line in _lines.Values)
        {
            line.Surface.BringToTop();
        }

        if (_previewLine is not null)
        {
            _previewLine.Surface.BringToTop();
        }

        foreach (var fading in _fading.Values)
        {
            if (fading.DustSurface is not null)
            {
                fading.DustSurface.BringToTop();
            }
            else
            {
                fading.Line.Surface.BringToTop();
            }
        }
    }

    /// <summary>
    /// Sets the current track's 封面调色板; <c>null</c> clears it (no playback,
    /// no cover or a failed extraction) so the manual colour path runs again.
    /// The palette is only a glyph fill input while 封面取色 is on. Changing it
    /// while lines are visible rebuilds them through the existing style refresh
    /// path, which keeps anchors and motion; with nothing on screen the next
    /// prepared line simply picks the new palette up.
    /// </summary>
    public void SetCoverPalette(CoverPalette? palette)
    {
        if (_disposed || Nullable.Equals(_coverPalette, palette))
        {
            return;
        }

        _coverPalette = palette;
        if (_config.Current.Appearance.CoverTint && (_lines.Count > 0 || _previewLine is not null))
        {
            RefreshStyle();
        }
    }

    public void RefreshStyle()
    {
        if (_disposed)
        {
            return;
        }

        InvalidateGlyphCacheForAppearance();

        var eligible = GetEligibleMonitors();
        foreach (var visible in _lines.Values.ToList())
        {
            var monitor = FindContainingMonitor(visible.Anchor, eligible);
            Rebuild(visible, monitor, preserveAnchor: monitor is not null);
        }

        if (_previewLine is not null)
        {
            RebuildPreview(_previewLine, eligible);
        }

        UpdateMusicReactiveState();
    }

    /// <summary>True while a synthetic preview line is on screen.</summary>
    public bool IsPreviewVisible => !_disposed && _previewLine is not null;

    /// <summary>
    /// Shows a synthetic line without going through the scheduler. An existing
    /// preview is replaced; real lyric lines are left untouched.
    /// </summary>
    public void ShowPreview(string text, string? translation = null)
    {
        if (_disposed || string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        StopPreviewTimers();

        var previousAnchor = _previewLine?.Anchor;
        if (_previewLine is not null)
        {
            BeginFade(_previewLine, animate: true);
            _previewLine = null;
        }

        UpdateMusicReactiveState();

        var monitor = PickMonitor();
        if (monitor is null)
        {
            UpdateClockState();
            UpdateMusicReactiveState();
            return;
        }

        var line = PreviewLineFactory.Create(text.Trim(), translation);
        var prepared = Prepare(
            line,
            0,
            monitor,
            anchorOverride: null,
            reservedAnchor: previousAnchor,
            syntheticPreview: true);
        if (prepared is null)
        {
            UpdateClockState();
            UpdateMusicReactiveState();
            return;
        }

        var visible = new VisibleLine(0, line, prepared, monitor.DpiScale);
        _previewLine = visible;
        UpdateMusicReactiveState();

        ShowSurface(visible);
        ApplyMotion(visible);
        visible.Timeline.ShowTranslation(_clock.Now);

        // The first unit is due at once; the rest follow one every 120 ms.
        var unitIndex = 0;
        if (line.Units.Count > 0)
        {
            visible.Timeline.Pop(0, animate: true, _clock.Now);
            visible.ShownUnitCount = 1;
            unitIndex = 1;
        }

        if (!TryRenderLine(visible, _clock.Now, 0))
        {
            DropSurface(visible);
            UpdateClockState();
            UpdateMusicReactiveState();
            return;
        }

        if (_userVisible)
        {
            visible.Surface.Show();
        }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(LinePreparation.PreviewUnitIntervalMs) };
        timer.Tick += (_, _) =>
        {
            if (_disposed || !ReferenceEquals(_previewLine, visible) || unitIndex >= line.Units.Count)
            {
                timer.Stop();
                _previewTimers.Remove(timer);
                UpdateClockState();
                return;
            }

            visible.Timeline.Pop(unitIndex, animate: true, _clock.Now);
            visible.ShownUnitCount = Math.Max(visible.ShownUnitCount, unitIndex + 1);
            unitIndex++;
            UpdateClockState();
        };
        _previewTimers.Add(timer);
        timer.Start();

        UpdateClockState();
    }

    /// <summary>Closes or fades only the preview line; real lyrics are untouched.</summary>
    public void StopPreview()
    {
        if (_disposed || _previewLine is null)
        {
            return;
        }

        StopPreviewTimers();
        var preview = _previewLine;
        _previewLine = null;
        BeginFade(preview, animate: true);
        ClearIdleGlyphCache();
        UpdateClockState();
        UpdateMusicReactiveState();
    }

    /// <summary>
    /// Releases baked glyphs when no lyric or preview line is left on screen.
    /// Called after the preview stops and when the settings window hides, so an
    /// idle overlay does not keep hundreds of bitmaps alive.
    /// </summary>
    public void ClearIdleGlyphCache()
    {
        if (_disposed || _lines.Count > 0 || _previewLine is not null)
        {
            return;
        }

        var releasedBytes = _cache.EstimatedBytes;
        _cache.Clear();
        AppLog.Info(
            $"Glyph cache cleared while the overlay is idle (released an estimated {releasedBytes} bytes).");

        // Fading surfaces still reference their bitmaps; reclaim once they are
        // gone so the idle process actually returns the memory.
        RequestMemoryReclaim("overlay-idle");
    }

    /// <summary>
    /// Debounces a background memory reclaim; the last reason wins and only one
    /// reclaim runs at a time. Must be called on the UI thread.
    /// </summary>
    public void RequestMemoryReclaim(string reason)
    {
        if (_disposed)
        {
            return;
        }

        // The guardrail compares this window with the one observed 60 s after
        // the reclaim; content visible at request time gates the trim fallback.
        _reclaimBeforeTiming = _frameTimings.Snapshot(Stopwatch.GetTimestamp());
        _reclaimHadVisibleContent = _lines.Count > 0 || _previewLine is not null;
        _reclaimReason = reason;
        _reclaimTimer.Stop();
        _reclaimTimer.Start();
    }

    private void RequestReclaimIfIdle(string reason)
    {
        if (_lines.Count == 0 && _previewLine is null && _fading.Count == 0)
        {
            RequestMemoryReclaim(reason);
        }
    }

    private void OnReclaimTick(object? sender, EventArgs e)
    {
        _reclaimTimer.Stop();
        if (_disposed || _reclaimReason is not { } reason)
        {
            return;
        }

        _reclaimReason = null;

        // A reclaim from an earlier request is still in flight; keep the reason
        // and retry after the debounce interval instead of dropping it.
        if (Interlocked.CompareExchange(ref _reclaimRunning, 1, 0) != 0)
        {
            _reclaimReason = reason;
            _reclaimTimer.Start();
            return;
        }

        _ = Task.Run(() => Reclaim(reason));
    }

    /// <summary>
    /// Runs on the thread pool. Collects without blocking, waits for the
    /// background collection to finish, then trims the working set unless an
    /// earlier reclaim degraded frame pacing while content is visible. Never
    /// blocks the UI thread.
    /// </summary>
    private void Reclaim(string reason)
    {
        var beforeTiming = _reclaimBeforeTiming;
        var hadVisibleContent = _reclaimHadVisibleContent;

        try
        {
            var beforeWorkingSet = ProcessMemory.GetPrivateWorkingSetBytes();
            var beforeHandles = ProcessMemory.GetHandleCount();

            GC.Collect(2, GCCollectionMode.Optimized, blocking: false, compacting: false);

            // The non-blocking collection finishes on its own threads; wait so
            // the trim actually returns the pages the collection released.
            Thread.Sleep(2000);

            if (_trimDuringPlaybackDisabled && hadVisibleContent)
            {
                AppLog.Info(
                    $"Memory reclaim after {reason}: GC only (trim skipped, degraded frame pacing).");
            }
            else
            {
                NativeMethods.TrimWorkingSet();
            }

            var afterWorkingSet = ProcessMemory.GetPrivateWorkingSetBytes();
            var afterHandles = ProcessMemory.GetHandleCount();
            AppLog.Info(
                $"Memory reclaim after {reason}: private WS {ProcessMemory.FormatMegabytes(beforeWorkingSet)} -> {ProcessMemory.FormatMegabytes(afterWorkingSet)}, handles {beforeHandles} -> {afterHandles}.");
            AppLog.Info(
                $"Frame timing before {reason}: avg {beforeTiming.AverageMs:F1} ms max {beforeTiming.MaxMs:F1} ms ({beforeTiming.Count}).");
        }
        finally
        {
            Interlocked.Exchange(ref _reclaimRunning, 0);
        }

        ScheduleFrameTimingCapture(beforeTiming);
    }

    /// <summary>
    /// Snapshots the 60-second window that follows a reclaim and disables
    /// trimming during visible playback if composition regressed. Never blocks
    /// the caller; the snapshot runs on the UI thread where frames are recorded.
    /// </summary>
    private void ScheduleFrameTimingCapture(FrameTiming before)
    {
        _ = CaptureFrameTimingAsync(before);
    }

    private async Task CaptureFrameTimingAsync(FrameTiming before)
    {
        await Task.Delay(TimeSpan.FromSeconds(60)).ConfigureAwait(false);

        try
        {
            _ = _dispatcher.BeginInvoke(() =>
            {
                if (_disposed)
                {
                    return;
                }

                var after = _frameTimings.Snapshot(Stopwatch.GetTimestamp());
                AppLog.Info(
                    $"Frame timing before: avg {before.AverageMs:F1} ms max {before.MaxMs:F1} ms ({before.Count}); after: avg {after.AverageMs:F1} ms max {after.MaxMs:F1} ms ({after.Count}).");

                if (ReclaimTrimPolicy.ShouldDisableTrim(before, after))
                {
                    _trimDuringPlaybackDisabled = true;
                    AppLog.Info(
                        "Frame pacing degraded: future reclaims will skip TrimWorkingSet while lyrics are visible.");
                }
            });
        }
        catch (InvalidOperationException)
        {
            // The dispatcher shut down before the capture could be queued.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _monitors.Changed -= OnMonitorsChanged;
        _monitorRefreshTimer.Stop();
        _monitorRefreshTimer.Tick -= OnMonitorRefreshTick;
        _reclaimTimer.Stop();
        _reclaimTimer.Tick -= OnReclaimTick;
        _topmostTimer.Stop();
        _topmostTimer.Tick -= OnTopmostTick;
        _parallaxPollTimer.Stop();
        _parallaxPollTimer.Tick -= OnParallaxPollTick;
        StopPreviewTimers();

        _clock.Tick -= OnFrameTick;
        _clock.Dispose();

        if (_materialCapabilities is not null)
        {
            _materialCapabilities.Changed -= OnMaterialCapabilitiesChanged;
        }

        if (_previewLine is not null)
        {
            _previewLine.Surface.Close();
            _previewLine = null;
        }

        foreach (var line in _lines.Values)
        {
            line.Surface.Close();
        }

        _lines.Clear();

        foreach (var fading in _fading.Values)
        {
            CloseFading(fading);
        }

        _fading.Clear();

        UpdateMusicReactiveState();
        _musicEnergy.Dispose();
    }

    private void ShowLine(int lineIndex, LyricDocument document, bool animate)
    {
        if (lineIndex < 0 || lineIndex >= document.Lines.Count)
        {
            return;
        }

        if (_lines.Remove(lineIndex, out var existing))
        {
            existing.Surface.Close();
        }

        var monitor = PickMonitor();
        if (monitor is null)
        {
            UpdateClockState();
            return;
        }

        var line = document.Lines[lineIndex];
        var prepared = Prepare(line, lineIndex, monitor, anchorOverride: null);
        if (prepared is null)
        {
            UpdateClockState();
            return;
        }

        var visible = new VisibleLine(lineIndex, line, prepared, monitor.DpiScale);

        _lines[lineIndex] = visible;
        ShowSurface(visible);
        ApplyMotion(visible);

        if (!animate)
        {
            var due = line.Units.Count(unit => unit.AppearAt <= line.Start);
            ShowUnitsStatically(visible, due);
        }

        visible.Timeline.ShowTranslation(_clock.Now);
        if (!TryRenderLine(visible, _clock.Now, 0))
        {
            DropSurface(visible);
            UpdateClockState();
            return;
        }

        if (_userVisible)
        {
            visible.Surface.Show();
        }

        UpdateClockState();
    }

    private void ShowUnit(int lineIndex, int unitIndex, bool animate)
    {
        if (_lines.TryGetValue(lineIndex, out var visible))
        {
            if (unitIndex < 0 || unitIndex >= visible.Line.Units.Count)
            {
                return;
            }

            // A seek replays already-shown units; re-popping them would replay
            // the animation on lyrics that were already on screen.
            if (unitIndex < visible.ShownUnitCount)
            {
                return;
            }

            visible.Timeline.Pop(unitIndex, animate, _clock.Now);
            visible.ShownUnitCount = Math.Max(visible.ShownUnitCount, unitIndex + 1);
            UpdateClockState();
        }
    }

    private void HideLine(int lineIndex)
    {
        if (!_lines.Remove(lineIndex, out var visible))
        {
            return;
        }

        BeginFade(visible, animate: true);
        UpdateClockState();
    }

    private void Rebuild(VisibleLine visible, MonitorInfo? monitor, bool preserveAnchor)
    {
        var target = monitor ?? PickMonitor();
        if (target is null)
        {
            _lines.Remove(visible.LineIndex);
            visible.Surface.Close();
            UpdateClockState();
            return;
        }

        _lines.Remove(visible.LineIndex);
        var prepared = Prepare(
            visible.Line,
            visible.LineIndex,
            target,
            preserveAnchor ? visible.Anchor : null);
        if (prepared is null)
        {
            visible.Surface.Close();
            UpdateClockState();
            return;
        }

        visible.Surface.Close();

        var replacement = new VisibleLine(
            visible.LineIndex,
            visible.Line,
            prepared,
            target.DpiScale)
        {
            ShownUnitCount = visible.ShownUnitCount,
        };

        _lines[replacement.LineIndex] = replacement;
        ShowSurface(replacement);
        ApplyMotion(replacement);
        ShowUnitsStatically(replacement, replacement.ShownUnitCount);
        replacement.Timeline.ShowTranslation(_clock.Now);
        if (!TryRenderLine(replacement, _clock.Now, 0))
        {
            DropSurface(replacement);
            UpdateClockState();
            return;
        }

        if (_userVisible)
        {
            replacement.Surface.Show();
        }

        UpdateClockState();
    }

    private void RebuildPreview(VisibleLine preview, IReadOnlyList<MonitorInfo> eligible)
    {
        var containing = FindContainingMonitor(preview.Anchor, eligible);
        var target = containing ?? PickMonitor();
        if (target is null)
        {
            _previewLine = null;
            preview.Surface.Close();
            UpdateClockState();
            return;
        }

        StopPreviewTimers();
        var prepared = Prepare(
            preview.Line,
            0,
            target,
            containing is not null ? preview.Anchor : null,
            syntheticPreview: true);
        if (prepared is null)
        {
            _previewLine = null;
            preview.Surface.Close();
            UpdateClockState();
            return;
        }

        preview.Surface.Close();

        var replacement = new VisibleLine(
            0,
            preview.Line,
            prepared,
            target.DpiScale)
        {
            ShownUnitCount = preview.ShownUnitCount,
        };

        _previewLine = replacement;
        ShowSurface(replacement);
        ApplyMotion(replacement);
        ShowUnitsStatically(replacement, replacement.ShownUnitCount);
        replacement.Timeline.ShowTranslation(_clock.Now);
        if (!TryRenderLine(replacement, _clock.Now, 0))
        {
            DropSurface(replacement);
            UpdateClockState();
            return;
        }

        if (_userVisible)
        {
            replacement.Surface.Show();
        }

        UpdateClockState();
    }

    private PreparedLine? Prepare(
        LyricLine line,
        int lineIndex,
        MonitorInfo monitor,
        PixelRect? anchorOverride,
        PixelRect? reservedAnchor = null,
        bool syntheticPreview = false)
    {
        var config = _config.Current;
        var dpiScale = monitor.DpiScale > 0 ? monitor.DpiScale : 1.0;

        GlyphMaterialCapabilities capabilities;
        try
        {
            capabilities = _materialCapabilities?.GetCapabilities(MaterialCapabilityService.IsMaterialActive(config.Appearance))
                ?? GlyphMaterialCapabilities.Unavailable;
        }
        catch (Exception ex)
        {
            // Capability detection must never take a lyric line down.
            AppLog.Error("Material capability detection failed; using the material fallback.", ex);
            capabilities = GlyphMaterialCapabilities.Unavailable;
        }

        var layout = PlanLine(line, lineIndex, config, dpiScale, monitor, capabilities);

        // The old window added a transparent border around the content; the
        // surface keeps it so exit motion and the perspective edge stay inside.
        var maxLineScale = MusicReactiveMapping.ScaleLimit(
            layout.Plan.ContentSize.Width,
            layout.Plan.ContentSize.Height,
            LinePreparation.WindowPadding);
        var musicReactive = new MusicReactiveOptions(
            config.Animation.MusicReactiveEnabled,
            config.Animation.MusicReactiveIntensity,
            syntheticPreview,
            maxLineScale);

        var surface = CreateSurface(
            ref layout,
            line,
            lineIndex,
            config,
            monitor,
            dpiScale,
            out var surfaceSize);
        if (surface is null)
        {
            return null;
        }

        var compositor = new LineCompositor(surface.PixelWidth, surface.PixelHeight);
        var timeline = new LineAnimationTimeline(
            layout.Plan,
            layout.Animation,
            SystemParameters.ClientAreaAnimation,
            _random.Next(),
            _musicEnergy,
            musicReactive,
            line);

        var anchor = anchorOverride is { } preferred
            ? FitAnchor(preferred, layout.Plan, monitor, dpiScale, config, reservedAnchor)
            : PlaceWindow(layout.Plan, monitor, dpiScale, config, reservedAnchor);

        // Every line owns its parallax state: it is born at the base pose, so a
        // rebuild (style change, monitor change) never carries a stale tilt.
        var parallax = new ParallaxMotion(layout.Plan, layout.Animation);

        return new PreparedLine(
            surface,
            layout.Plan,
            timeline,
            compositor,
            anchor,
            surfaceSize.OffsetX,
            surfaceSize.OffsetY,
            layout.StyleOpacity,
            layout.Animation.Mode,
            parallax,
            layout.Style.Recipe,
            layout.Style.BaseColor);
    }

    /// <summary>
    /// Lays a line out with the one shared preparation call: the overlay's
    /// cache, measurer, random stream, ambient-motion gate and current 封面调色板
    /// always travel together. Both the initial preparation and the
    /// glass-presenter failure fallback go through here, so the argument clump
    /// lives in one place only.
    /// </summary>
    private LinePlan PlanLine(
        LyricLine line,
        int lineIndex,
        AppConfig config,
        double dpiScale,
        MonitorInfo monitor,
        GlyphMaterialCapabilities capabilities) =>
        LinePreparation.Plan(
            line,
            lineIndex,
            config,
            dpiScale,
            monitor.WorkArea,
            _cache,
            _measurer,
            _random,
            SystemParameters.ClientAreaAnimation,
            _coverPalette,
            capabilities);

    /// <summary>
    /// Creates the line surface and its presenter. Glass lines get the
    /// composition glass presenter; every other line keeps the layered window
    /// presenter. When glass cannot be created for this line (window, surface,
    /// effect graph), the line is re-planned with "glass unavailable" so it
    /// falls back to the clean baked material, and the failure is reported once
    /// to the capability service.
    /// </summary>
    private LineRenderSurface? CreateSurface(
        ref LinePlan layout,
        LyricLine line,
        int lineIndex,
        AppConfig config,
        MonitorInfo monitor,
        double dpiScale,
        out LineSurfaceSize surfaceSize)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            surfaceSize = LinePreparation.SurfaceSize(layout.Plan, dpiScale);
            var glass = layout.Style.RenderMode == GlyphRenderMode.Glass;
            try
            {
                ILayerPresenter presenter = glass
                    ? new CompositionGlassPresenter(surfaceSize.PixelWidth, surfaceSize.PixelHeight, layout.Style.Recipe)
                    : new Win32LayerPresenter(surfaceSize.PixelWidth, surfaceSize.PixelHeight);
                return new LineRenderSurface(surfaceSize.PixelWidth, surfaceSize.PixelHeight, presenter);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (!glass)
                {
                    // A transient desktop failure (topology change, session
                    // switch) must drop this line instead of taking the process
                    // down.
                    var win32 = ex as Win32Exception;
                    AppLog.Error(
                        $"Layer surface creation failed for line {lineIndex} (Win32 error {win32?.NativeErrorCode.ToString(CultureInfo.InvariantCulture) ?? "none"}); skipping the line.",
                        ex);
                    return null;
                }

                // The composition glass presenter failed: degrade the material
                // once (logged by the service), rebuild this line's layout as
                // the clean material fallback and create a layered surface.
                _materialCapabilities?.ReportGlassFailure("creating the glass presenter", ex);
                AppLog.Warn($"Glass presenter creation failed for line {lineIndex}; using the material fallback for this line.");
                layout = PlanLine(line, lineIndex, config, dpiScale, monitor, GlyphMaterialCapabilities.Unavailable);
            }
        }

        surfaceSize = LinePreparation.SurfaceSize(layout.Plan, dpiScale);
        return null;
    }

    /// <summary>
    /// Raised by the capability service when glass becomes available or
    /// degrades. The refresh is posted so a failure reported from inside the
    /// frame loop (or from the probe during preparation) cannot re-enter the
    /// rebuild it is already part of.
    /// </summary>
    private void OnMaterialCapabilitiesChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        _dispatcher.BeginInvoke(new Action(() =>
        {
            if (!_disposed)
            {
                RefreshStyle();
            }
        }));
    }

    private PixelRect FitAnchor(
        PixelRect preferred,
        LineLayoutPlan plan,
        MonitorInfo monitor,
        double dpiScale,
        AppConfig config,
        PixelRect? reservedAnchor)
    {
        var width = (plan.ContentSize.Width + LinePreparation.WindowPadding * 2) * dpiScale;
        var height = (plan.ContentSize.Height + LinePreparation.WindowPadding * 2) * dpiScale;
        var clamped = ClampInto(new PixelRect(preferred.X, preferred.Y, width, height), monitor.WorkArea);

        // When the rebuilt surface no longer fits at the old anchor, fall back
        // to a fresh random placement inside the monitor instead of clipping it.
        return clamped.Width + 0.5 >= width && clamped.Height + 0.5 >= height
            ? clamped
            : PlaceWindow(plan, monitor, dpiScale, config, reservedAnchor);
    }

    private PixelRect PlaceWindow(
        LineLayoutPlan plan,
        MonitorInfo monitor,
        double dpiScale,
        AppConfig config,
        PixelRect? reservedAnchor = null)
    {
        IReadOnlyList<PixelRect> occupied = config.Layout.AvoidOverlap
            ? _lines.Values
                .Select(line => line.Anchor)
                .Concat(_fading.Values.Select(fading => fading.Anchor))
                .Concat(_previewLine is not null ? new[] { _previewLine.Anchor } : Array.Empty<PixelRect>())
                .Concat(reservedAnchor is { } reserved ? new[] { reserved } : Array.Empty<PixelRect>())
                .ToList()
            : Array.Empty<PixelRect>();

        return LinePlacement.Place(plan, dpiScale, config, monitor.WorkArea, occupied, _random);
    }

    private void OnMonitorsChanged()
    {
        if (_disposed)
        {
            return;
        }

        // Display notifications can arrive in bursts; coalesce them so the
        // topology has settled before any line is rebuilt.
        _monitorRefreshTimer.Stop();
        _monitorRefreshTimer.Start();
    }

    private void OnMonitorRefreshTick(object? sender, EventArgs e)
    {
        _monitorRefreshTimer.Stop();
        ReconcileWithMonitors();
    }

    private void ReconcileWithMonitors()
    {
        if (_disposed)
        {
            return;
        }

        var eligible = GetEligibleMonitors();
        if (eligible.Count == 0)
        {
            // A topology change can transiently enumerate no monitors. Keep the
            // existing lyric surfaces and retry on the next notification instead
            // of destroying them, but drop the synthetic preview.
            if (_previewLine is not null)
            {
                StopPreviewTimers();
                var preview = _previewLine;
                _previewLine = null;
                preview.Surface.Close();
                UpdateClockState();
            }

            UpdateMusicReactiveState();
            return;
        }

        InvalidateGlyphCacheForDisplays(eligible);

        foreach (var visible in _lines.Values.ToList())
        {
            var monitor = FindContainingMonitor(visible.Anchor, eligible);
            if (monitor is not null && Math.Abs(monitor.DpiScale - visible.DpiScale) < 0.001)
            {
                continue;
            }

            Rebuild(visible, monitor, preserveAnchor: monitor is not null);
        }

        if (_previewLine is not null)
        {
            var preview = _previewLine;
            var monitor = FindContainingMonitor(preview.Anchor, eligible);
            if (monitor is null || Math.Abs(monitor.DpiScale - preview.DpiScale) >= 0.001)
            {
                RebuildPreview(preview, eligible);
            }
        }

        UpdateMusicReactiveState();
    }

    private IReadOnlyList<MonitorInfo> GetEligibleMonitors()
    {
        var all = _monitors.GetMonitors();
        if (all.Count == 0)
        {
            return all;
        }

        var configured = _config.Current.Layout.Monitors;
        if (configured.Count == 0)
        {
            return all;
        }

        var selected = all
            .Where(monitor => configured.Contains(monitor.Id, StringComparer.OrdinalIgnoreCase))
            .ToList();

        return selected.Count > 0 ? selected : all;
    }

    /// <summary>
    /// Drops baked glyphs when the configured font face changes. Color and size
    /// variants are part of the cache key and are bounded by its LRU, so they do
    /// not need a flush (sliders would otherwise clear the cache continuously).
    /// </summary>
    private void InvalidateGlyphCacheForAppearance()
    {
        var appearance = _config.Current.Appearance;
        if (string.Equals(_glyphFontFamily, appearance.FontFamily, StringComparison.Ordinal)
            && string.Equals(_glyphWeight, appearance.FontWeight, StringComparison.Ordinal))
        {
            return;
        }

        _glyphFontFamily = appearance.FontFamily;
        _glyphWeight = appearance.FontWeight;
        _cache.Clear();
        AppLog.Info("Glyph cache cleared after font family/weight change.");
    }

    /// <summary>
    /// Drops baked glyphs when the set of monitor DPI scales changes. Only
    /// topology/DPI notifications reach this path, never the render tick.
    /// </summary>
    private void InvalidateGlyphCacheForDisplays(IReadOnlyList<MonitorInfo> monitors)
    {
        var signature = BuildDpiSignature(monitors);
        if (string.Equals(signature, _displayDpiSignature, StringComparison.Ordinal))
        {
            return;
        }

        _displayDpiSignature = signature;
        _cache.Clear();
        AppLog.Info("Glyph cache cleared after display DPI change.");
    }

    private static string BuildDpiSignature(IReadOnlyList<MonitorInfo> monitors) =>
        string.Join(
            ";",
            monitors
                .Select(monitor => Math.Round(monitor.DpiScale, 3).ToString(CultureInfo.InvariantCulture))
                .OrderBy(scale => scale, StringComparer.Ordinal));

    private MonitorInfo? PickMonitor()
    {
        var eligible = GetEligibleMonitors();
        return eligible.Count == 0 ? null : eligible[_random.Next(eligible.Count)];
    }

    private static MonitorInfo? FindContainingMonitor(PixelRect rect, IReadOnlyList<MonitorInfo> monitors)
    {
        foreach (var monitor in monitors)
        {
            var area = monitor.WorkArea;
            if (rect.X >= area.X
                && rect.Y >= area.Y
                && rect.Right <= area.Right
                && rect.Bottom <= area.Bottom)
            {
                return monitor;
            }
        }

        return null;
    }

    private static PixelRect ClampInto(PixelRect rect, PixelRect area)
    {
        var width = Math.Min(rect.Width, area.Width);
        var height = Math.Min(rect.Height, area.Height);
        var x = Math.Clamp(rect.X, area.X, Math.Max(area.X, area.Right - width));
        var y = Math.Clamp(rect.Y, area.Y, Math.Max(area.Y, area.Bottom - height));
        return new PixelRect(x, y, width, height);
    }

    private void ApplyVisibilityToAll()
    {
        foreach (var line in _lines.Values.ToList())
        {
            ApplyVisibility(line);
            ApplyMotion(line);
        }

        foreach (var fading in _fading.Values.ToList())
        {
            if (fading.DustSurface is not null)
            {
                if (_userVisible)
                {
                    fading.DustSurface.Show();
                }
                else
                {
                    fading.DustSurface.Hide();
                }
            }
            else
            {
                ApplyVisibility(fading.Line);
            }
        }

        if (_previewLine is not null)
        {
            ApplyVisibility(_previewLine);
            ApplyMotion(_previewLine);
        }

        UpdateClockState();
    }

    private bool MotionAllowed => !_disposed && _userVisible;

    private void ApplyMotion(VisibleLine line) =>
        line.Timeline.SetMotionEnabled(MotionAllowed && SystemParameters.ClientAreaAnimation);

    private void ApplyVisibility(VisibleLine line)
    {
        if (!_userVisible)
        {
            // The cursor poll stops while hidden, so drop the tilt now instead
            // of showing a stale pose when the overlay comes back.
            line.Parallax.Reset();
            line.Surface.Hide();
            return;
        }

        line.Surface.PlaceAt(line.Anchor);

        // The clock was stopped while hidden, so redraw once to catch up with
        // the wall clock before the surface becomes visible again.
        if (!TryRenderLine(line, _clock.Now, 0))
        {
            DropSurface(line);
            return;
        }

        line.Surface.Show();
    }

    private void DropSurface(VisibleLine line)
    {
        line.Surface.Close();
        _fading.Remove(line);
        if (ReferenceEquals(_previewLine, line))
        {
            _previewLine = null;
        }
        else if (_lines.TryGetValue(line.LineIndex, out var current) && ReferenceEquals(current, line))
        {
            _lines.Remove(line.LineIndex);
        }
    }

    private void ShowSurface(VisibleLine line)
    {
        // The pixels are drawn before the surface is revealed, so the first
        // Show never flashes an empty or stale window.
        line.Surface.PlaceAt(line.Anchor);
        if (!_userVisible)
        {
            line.Surface.Hide();
        }
    }

    private void ShowUnitsStatically(VisibleLine visible, int count)
    {
        var now = _clock.Now;
        var limit = Math.Min(count, visible.Line.Units.Count);
        for (var index = 0; index < limit; index++)
        {
            visible.Timeline.Pop(index, animate: false, now);
        }

        visible.ShownUnitCount = Math.Max(visible.ShownUnitCount, limit);
    }

    private void UpdateClockState()
    {
        UpdateParallaxPolling();

        if (_disposed || !_userVisible)
        {
            ReleaseFadingSurfaces();
            _clock.Stop();
            return;
        }

        // Exits and queued preview pops keep the clock alive on their own.
        if (_previewTimers.Count > 0 || _fading.Count > 0)
        {
            _clock.Start();
            return;
        }

        foreach (var line in _lines.Values)
        {
            if (line.Timeline.HasActiveFrame
                || line.Surface.NeedsPresent(line.Timeline.FrameVersion)
                || line.Parallax.NeedsFrame)
            {
                _clock.Start();
                return;
            }
        }

        if (_previewLine is not null
            && (_previewLine.Timeline.HasActiveFrame
                || _previewLine.Surface.NeedsPresent(_previewLine.Timeline.FrameVersion)
                || _previewLine.Parallax.NeedsFrame))
        {
            _clock.Start();
            return;
        }

        _clock.Stop();
    }

    /// <summary>
    /// Whether the cursor has to be polled at all: the mouse parallax switch is
    /// on, the overlay is user-visible (the fullscreen-hide path maps to this)
    /// and at least one line is on screen (normal lines or the live preview;
    /// fading copies do not count).
    /// </summary>
    private bool ShouldPollParallax() =>
        !_disposed
        && _userVisible
        && _config.Current.Animation.PerspectiveParallax
        && (_lines.Count > 0 || _previewLine is not null);

    /// <summary>
    /// Keeps the ~60 ms cursor poll running only while <see cref="ShouldPollParallax"/>
    /// holds; called from every clock-state update so lifecycle changes,
    /// visibility toggles and config refreshes all land here.
    /// </summary>
    private void UpdateParallaxPolling()
    {
        if (ShouldPollParallax())
        {
            if (!_parallaxPollTimer.IsEnabled)
            {
                _parallaxPollTimer.Start();
            }
        }
        else if (_parallaxPollTimer.IsEnabled)
        {
            _parallaxPollTimer.Stop();
        }
    }

    private (int X, int Y)? SampleCursor()
    {
        try
        {
            return _cursorSource();
        }
        catch (Exception ex)
        {
            // A failed read must only skip this frame, never break the tick.
            AppLog.Error("Cursor sampling failed; skipping the mouse parallax frame.", ex);
            return null;
        }
    }

    private static void SetParallaxCursor(VisibleLine line, (int X, int Y) cursor) =>
        line.Parallax.SetCursorPixels(
            cursor.X,
            cursor.Y,
            line.Anchor,
            line.OffsetX,
            line.OffsetY,
            line.DpiScale);

    /// <summary>
    /// Whether a 60 ms parallax poll tick has to read the cursor. While the
    /// 16 ms frame clock runs, <see cref="OnFrameTick"/> already samples the
    /// cursor once per frame, so the poll stays quiet and does not duplicate
    /// the read; as soon as the clock stops the next poll reads again and can
    /// wake it when the cursor moves back into range. Hidden overlays and
    /// stages without a visible line never poll at all.
    /// </summary>
    internal static bool PollShouldReadCursor(bool shouldPoll, bool frameClockRunning) =>
        shouldPoll && !frameClockRunning;

    /// <summary>
    /// Slow poll that decides when the 16 ms frame clock has to wake up for
    /// mouse parallax. It only reads the cursor while the frame clock is
    /// stopped, compares the resulting target with each line's current pose,
    /// and anything that actually changed marks the surface stale and
    /// restarts the frame clock.
    /// </summary>
    private void OnParallaxPollTick(object? sender, EventArgs e)
    {
        if (_disposed || !ShouldPollParallax())
        {
            UpdateParallaxPolling();
            return;
        }

        // The 16 ms frame clock samples the cursor every frame; reading it
        // here as well would only repeat the same probe twice per frame.
        if (!PollShouldReadCursor(shouldPoll: true, frameClockRunning: _clock.IsRunning))
        {
            return;
        }

        if (SampleCursor() is not { } cursor)
        {
            return;
        }

        var wake = false;
        foreach (var line in _lines.Values)
        {
            if (!line.Parallax.Active)
            {
                continue;
            }

            SetParallaxCursor(line, cursor);
            if (line.Parallax.NeedsFrame)
            {
                line.Surface.Invalidate();
                wake = true;
            }
        }

        if (_previewLine is { } preview && preview.Parallax.Active)
        {
            SetParallaxCursor(preview, cursor);
            if (preview.Parallax.NeedsFrame)
            {
                preview.Surface.Invalidate();
                wake = true;
            }
        }

        if (wake)
        {
            _clock.Start();
        }
    }

    private void StopPreviewTimers()
    {
        foreach (var timer in _previewTimers)
        {
            timer.Stop();
        }

        _previewTimers.Clear();
    }

    private static Random CreateRandom()
    {
        var value = Environment.GetEnvironmentVariable(SeedVariable);
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seed)
            ? new Random(seed)
            : new Random();
    }

    private static class NativeMethods
    {
        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetProcessWorkingSetSize(
            IntPtr process,
            IntPtr minimumWorkingSetSize,
            IntPtr maximumWorkingSetSize);

        /// <summary>
        /// Pages out the working set without releasing committed memory.
        /// Reclaims run for idle and settings-close events and may trim while a
        /// line is visible, unless frame pacing has degraded and trimming is
        /// disabled during playback.
        /// </summary>
        internal static void TrimWorkingSet() =>
            SetProcessWorkingSetSize(GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1));
    }

    private sealed class VisibleLine
    {
        public VisibleLine(
            int lineIndex,
            LyricLine line,
            PreparedLine prepared,
            double dpiScale)
        {
            LineIndex = lineIndex;
            Line = line;
            Surface = prepared.Surface;
            Plan = prepared.Plan;
            Timeline = prepared.Timeline;
            Compositor = prepared.Compositor;
            Anchor = prepared.Anchor;
            OffsetX = prepared.OffsetX;
            OffsetY = prepared.OffsetY;
            StyleOpacity = prepared.StyleOpacity;
            MotionMode = prepared.MotionMode;
            Parallax = prepared.Parallax;
            DpiScale = dpiScale;
            Recipe = prepared.Recipe;
            FillColor = prepared.FillColor;
        }

        public int LineIndex { get; }

        public LyricLine Line { get; }

        public LineRenderSurface Surface { get; }

        public LineLayoutPlan Plan { get; }

        public LineAnimationTimeline Timeline { get; }

        public LineCompositor Compositor { get; }

        public PixelRect Anchor { get; }

        public int OffsetX { get; }

        public int OffsetY { get; }

        public double StyleOpacity { get; }

        /// <summary>Motion mode captured when the line was laid out.</summary>
        public MotionMode MotionMode { get; }

        /// <summary>Mouse parallax pose and per-frame matrix of this line.</summary>
        public ParallaxMotion Parallax { get; }

        public double DpiScale { get; }

        /// <summary>Resolved material recipe of the line (zero recipe for Standard).</summary>
        public GlyphMaterialRecipe Recipe { get; }

        /// <summary>Base glyph colour used as the representative glass dust snapshot fill.</summary>
        public Color FillColor { get; }

        public int ShownUnitCount { get; set; }
    }

    private sealed record PreparedLine(
        LineRenderSurface Surface,
        LineLayoutPlan Plan,
        LineAnimationTimeline Timeline,
        LineCompositor Compositor,
        PixelRect Anchor,
        int OffsetX,
        int OffsetY,
        double StyleOpacity,
        MotionMode MotionMode,
        ParallaxMotion Parallax,
        GlyphMaterialRecipe Recipe,
        Color FillColor);
}
