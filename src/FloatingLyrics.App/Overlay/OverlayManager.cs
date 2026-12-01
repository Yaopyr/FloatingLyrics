using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Placement;
using Size = System.Windows.Size;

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
public sealed class OverlayManager : IDisposable
{
    private const double WindowPadding = 120;
    private const double MinFontScale = 0.5;
    private const double TranslationScale = 0.55;
    private const double TranslationOpacity = 0.85;
    private const int PreviewUnitIntervalMs = 120;
    private const string SeedVariable = "FL_DETERMINISTIC_SEED";
    private static readonly TimeSpan GlyphCacheLogInterval = TimeSpan.FromSeconds(60);

    // The dust overlay reaches this far past the line window on every side so
    // the particles can disperse without being clipped.
    private const double DustMarginDip = 180;

    // The dust buffer is cropped to the ink bounding box. Expanding it by the
    // window padding plus the old margin keeps at least the old distance from
    // any ink pixel to the buffer edge, which covers the particle travel.
    private const double DustCropPaddingDip = WindowPadding + DustMarginDip;

    private readonly MonitorService _monitors;
    private readonly GlyphBitmapCache _cache;
    private readonly ConfigService _config;
    private readonly LineStyleFactory _styleFactory = new();
    private readonly TextMeasurer _measurer = new();
    private readonly OverlayFrameClock _clock = new();
    private readonly Random _random;
    private readonly Dictionary<int, VisibleLine> _lines = new();
    private readonly Dictionary<VisibleLine, FadingLine> _fading = new();
    private readonly List<VisibleLine> _frameLines = [];
    private readonly List<FadingLine> _frameFading = [];
    private readonly List<DispatcherTimer> _previewTimers = new();
    private readonly DispatcherTimer _monitorRefreshTimer;
    private readonly DispatcherTimer _idleTrimTimer;
    private readonly DispatcherTimer _topmostTimer;
    private VisibleLine? _previewLine;
    private byte[]? _dustSnapshot;
    private string _glyphFontFamily;
    private string _glyphWeight;
    private string _displayDpiSignature;
    private DateTime _lastGlyphCacheLogUtc = DateTime.MinValue;
    private bool _userVisible = true;
    private bool _disposed;

    public OverlayManager(MonitorService monitors, GlyphBitmapCache cache, ConfigService config)
    {
        _monitors = monitors ?? throw new ArgumentNullException(nameof(monitors));
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _config = config ?? throw new ArgumentNullException(nameof(config));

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

        _idleTrimTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(1200),
        };
        _idleTrimTimer.Tick += OnIdleTrimTick;

        // Independent from the 16 ms frame clock: the window must be pushed back
        // to the top layer even while a static line is not being re-rendered.
        _topmostTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _topmostTimer.Tick += OnTopmostTick;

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

        _idleTrimTimer.Stop();
        StopPreviewTimers();

        var previousAnchor = _previewLine?.Anchor;
        if (_previewLine is not null)
        {
            BeginFade(_previewLine, animate: true);
            _previewLine = null;
        }

        var monitor = PickMonitor();
        if (monitor is null)
        {
            UpdateClockState();
            return;
        }

        var line = CreatePreviewLine(text.Trim(), translation);
        var prepared = Prepare(line, 0, monitor, anchorOverride: null, reservedAnchor: previousAnchor);
        if (prepared is null)
        {
            UpdateClockState();
            return;
        }

        var visible = new VisibleLine(0, line, prepared, monitor.DpiScale);
        _previewLine = visible;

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
            _previewLine = null;
            UpdateClockState();
            return;
        }

        if (_userVisible)
        {
            visible.Surface.Show();
        }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(PreviewUnitIntervalMs) };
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

        // Fading surfaces still reference their bitmaps; collect once they are
        // gone so the idle process actually returns the memory.
        _idleTrimTimer.Stop();
        _idleTrimTimer.Start();
    }

    private void OnIdleTrimTick(object? sender, EventArgs e)
    {
        _idleTrimTimer.Stop();
        if (_disposed || _lines.Count > 0 || _previewLine is not null)
        {
            return;
        }

        // The dust snapshot is only needed while a dissolve runs; drop the
        // manager's reference before collecting so the collection can actually
        // reclaim it. An in-flight dissolve keeps its own reference until it
        // finishes, which is fine because it is already behind the idle point.
        _dustSnapshot = null;

        GC.Collect(2, GCCollectionMode.Optimized, blocking: false, compacting: false);

        var before = Environment.WorkingSet;
        NativeMethods.TrimWorkingSet();
        AppLog.Info(
            $"Idle overlay memory trim completed (working set {before / (1024 * 1024)} MB -> {Environment.WorkingSet / (1024 * 1024)} MB).");
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _dustSnapshot = null;
        _monitors.Changed -= OnMonitorsChanged;
        _monitorRefreshTimer.Stop();
        _monitorRefreshTimer.Tick -= OnMonitorRefreshTick;
        _idleTrimTimer.Stop();
        _idleTrimTimer.Tick -= OnIdleTrimTick;
        _topmostTimer.Stop();
        _topmostTimer.Tick -= OnTopmostTick;
        StopPreviewTimers();

        _clock.Tick -= OnFrameTick;
        _clock.Dispose();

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
    }

    private void ShowLine(int lineIndex, LyricDocument document, bool animate)
    {
        if (lineIndex < 0 || lineIndex >= document.Lines.Count)
        {
            return;
        }

        _idleTrimTimer.Stop();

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
            containing is not null ? preview.Anchor : null);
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
        PixelRect? reservedAnchor = null)
    {
        var config = _config.Current;
        var dpiScale = monitor.DpiScale > 0 ? monitor.DpiScale : 1.0;
        var animation = CreateAnimationSettings(config);
        var translation = config.Lyrics.ShowTranslation && !string.IsNullOrWhiteSpace(line.Translation)
            ? new TranslationStyle(TranslationScale, TranslationOpacity)
            : null;

        var style = _styleFactory.Create(config, lineIndex, dpiScale, _random);
        var plan = LineLayoutBuilder.Build(
            line,
            style,
            _cache,
            animation,
            translation,
            _measurer,
            _random,
            SystemParameters.ClientAreaAnimation);

        var maxWidth = monitor.WorkArea.Width * config.Layout.MaxWidthRatio;
        var surfaceWidth = (plan.ContentSize.Width + WindowPadding * 2) * dpiScale;
        if (maxWidth > 0 && surfaceWidth > maxWidth)
        {
            var ratio = Math.Clamp(maxWidth / surfaceWidth, MinFontScale, 1.0);
            if (ratio < 1.0)
            {
                style = style with { FontSize = style.FontSize * ratio };
                plan = LineLayoutBuilder.Build(
                    line,
                    style,
                    _cache,
                    animation,
                    translation,
                    _measurer,
                    _random,
                    SystemParameters.ClientAreaAnimation);
            }
        }

        // The old window added a transparent border around the content; the
        // surface keeps it so exit motion and the perspective edge stay inside.
        var surfaceDip = new Size(
            plan.ContentSize.Width + WindowPadding * 2,
            plan.ContentSize.Height + WindowPadding * 2);
        LineRenderSurface surface;
        try
        {
            var lineSurfaceWidth = Math.Max(1, (int)Math.Ceiling(surfaceDip.Width * dpiScale));
            var lineSurfaceHeight = Math.Max(1, (int)Math.Ceiling(surfaceDip.Height * dpiScale));
            surface = new LineRenderSurface(
                lineSurfaceWidth,
                lineSurfaceHeight,
                new Win32LayerPresenter(lineSurfaceWidth, lineSurfaceHeight));
        }
        catch (Win32Exception ex)
        {
            // A transient desktop failure (topology change, session switch) must
            // drop this line instead of taking the process down.
            AppLog.Error(
                $"Layer surface creation failed for line {lineIndex} (Win32 error {ex.NativeErrorCode}); skipping the line.",
                ex);
            return null;
        }

        var compositor = new LineCompositor(surface.PixelWidth, surface.PixelHeight);
        var timeline = new LineAnimationTimeline(
            plan,
            animation,
            SystemParameters.ClientAreaAnimation,
            _random.Next());
        var paddingPixels = (int)Math.Round(WindowPadding * dpiScale);

        var anchor = anchorOverride is { } preferred
            ? FitAnchor(preferred, plan, monitor, dpiScale, config, reservedAnchor)
            : PlaceWindow(plan, monitor, dpiScale, config, reservedAnchor);

        return new PreparedLine(
            surface,
            plan,
            timeline,
            compositor,
            anchor,
            paddingPixels,
            paddingPixels,
            Math.Clamp(style.Opacity, 0, 1),
            animation.Mode);
    }

    private PixelRect FitAnchor(
        PixelRect preferred,
        LineLayoutPlan plan,
        MonitorInfo monitor,
        double dpiScale,
        AppConfig config,
        PixelRect? reservedAnchor)
    {
        var width = (plan.ContentSize.Width + WindowPadding * 2) * dpiScale;
        var height = (plan.ContentSize.Height + WindowPadding * 2) * dpiScale;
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
        var width = (plan.ContentSize.Width + WindowPadding * 2) * dpiScale;
        var height = (plan.ContentSize.Height + WindowPadding * 2) * dpiScale;
        var margin = Math.Max(0, config.Layout.Margin) * dpiScale;
        var gap = Math.Max(0, config.Layout.Gap) * dpiScale;
        IReadOnlyList<PixelRect> occupied = config.Layout.AvoidOverlap
            ? _lines.Values
                .Select(line => line.Anchor)
                .Concat(_fading.Values.Select(fading => fading.Anchor))
                .Concat(_previewLine is not null ? new[] { _previewLine.Anchor } : Array.Empty<PixelRect>())
                .Concat(reservedAnchor is { } reserved ? new[] { reserved } : Array.Empty<PixelRect>())
                .ToList()
            : Array.Empty<PixelRect>();

        return PlacementEngine.Place(
            width,
            height,
            new[] { monitor.WorkArea },
            occupied,
            new PlacementOptions(margin, gap),
            _random);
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

    /// <summary>
    /// Starts one line exit. Every configured effect maps to its pure timeline
    /// animation; dust snapshots the last composited frame and hands it to a
    /// dedicated particle surface. The fading entry reserves the line's anchor
    /// until both the line (or dust) surface is gone.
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

        // Only one dust dissolve can run at a time; the old code also prepared a
        // dust window per line, but the design budgets a single global buffer.
        if (effect == ExitEffect.Dust
            && _fading.Values.Any(fading => fading.Dust is not null))
        {
            effect = ExitEffect.Fade;
        }

        var fading = new FadingLine(line, line.Anchor);

        // The old dust exit collapsed the line's children immediately when
        // system animations were off and never showed the particle window.
        if (effect == ExitEffect.Dust && !SystemParameters.ClientAreaAnimation)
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
    /// Snapshots the last full-opacity DIB frame into one reusable buffer,
    /// starts the particle dissolve on a second layered surface cropped to the
    /// ink plus the old travel padding and closes the line surface immediately.
    /// Returns false when the exit must fall back to a plain fade.
    /// </summary>
    private bool TryStartDust(FadingLine fading, int fadeMs)
    {
        var line = fading.Line;
        var dpr = Math.Clamp(line.DpiScale, 1, 2);
        var paddingPixels = (int)Math.Ceiling(DustCropPaddingDip * dpr);

        // The line surface draws straight into its DIB, so the snapshot is one
        // copy into a buffer reused by every dust exit; the line surface can
        // still close immediately and no per-line managed frame stays alive.
        var snapshotWidth = line.Surface.PixelWidth;
        var snapshotHeight = line.Surface.PixelHeight;
        var snapshotLength = snapshotWidth * snapshotHeight * 4;
        var linePixels = line.Surface.FrameBuffer;
        if (snapshotWidth < 2 || snapshotHeight < 2 || linePixels.Length < snapshotLength)
        {
            return false;
        }

        var snapshot = _dustSnapshot;
        if (snapshot is null || snapshot.Length < snapshotLength)
        {
            snapshot = new byte[snapshotLength];
            _dustSnapshot = snapshot;
        }

        linePixels[..snapshotLength].CopyTo(snapshot);

        var glyphWidths = line.MotionMode == MotionMode.PerCharacter
            ? line.Plan.Glyphs.Select(glyph => glyph.Bitmap.Width).ToList()
            : null;
        var dust = DustExit.Create(
            snapshot,
            snapshotWidth,
            snapshotHeight,
            dpr,
            paddingPixels,
            _random.Next(),
            glyphWidths);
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
            dustSurface.Present(line.StyleOpacity, frameVersion: 0, force: true);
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

    private static void RenderLine(
        VisibleLine line,
        TimeSpan now,
        double deltaSeconds,
        bool force = false)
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
            line.Timeline.FrameVersion,
            force);
    }

    private bool TryRenderLine(
        VisibleLine line,
        TimeSpan now,
        double deltaSeconds,
        bool force = false)
    {
        try
        {
            RenderLine(line, now, deltaSeconds, force);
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

        _frameLines.Clear();
        foreach (var line in _lines.Values)
        {
            _frameLines.Add(line);
        }

        foreach (var line in _frameLines)
        {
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

        if (_previewLine is not null
            && (_previewLine.Timeline.HasActiveFrame
                || _previewLine.Surface.NeedsPresent(_previewLine.Timeline.FrameVersion))
            && !TryRenderLine(_previewLine, now, deltaSeconds))
        {
            _previewLine = null;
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
                    }

                    continue;
                }

                var line = fading.Line;
                if (!TryRenderLine(line, now, deltaSeconds, force: true)
                    || line.Timeline.ExitCompleted(now))
                {
                    _fading.Remove(line);
                    CloseFading(fading);
                }
            }
        }

        LogGlyphCacheUsage();
        UpdateClockState();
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
            $"Glyph cache estimate {_cache.EstimatedBytes / (1024.0 * 1024.0):F1} MB of {_cache.BudgetBytes / (1024 * 1024)} MB budget.");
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
            surface.Present(fading.Line.StyleOpacity, frameVersion: 0, force: true);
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
        // The dust snapshot is only valid while its dissolve runs. Drop the
        // manager's reference as soon as the dust entry closes, so it is freed
        // at the end of the dissolve rather than at overall idle.
        if (fading.Dust is not null)
        {
            _dustSnapshot = null;
        }

        fading.Line.Surface.Close();
        fading.DustSurface?.Close();
        fading.Dust?.Dispose();
        fading.DustSurface = null;
        fading.Dust = null;
    }

    private void UpdateClockState()
    {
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
                || line.Surface.NeedsPresent(line.Timeline.FrameVersion))
            {
                _clock.Start();
                return;
            }
        }

        if (_previewLine is not null
            && (_previewLine.Timeline.HasActiveFrame
                || _previewLine.Surface.NeedsPresent(_previewLine.Timeline.FrameVersion)))
        {
            _clock.Start();
            return;
        }

        _clock.Stop();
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
    }

    private void StopPreviewTimers()
    {
        foreach (var timer in _previewTimers)
        {
            timer.Stop();
        }

        _previewTimers.Clear();
    }

    private static AnimationSettings CreateAnimationSettings(AppConfig config)
    {
        var animation = config.Animation;
        return new AnimationSettings(
            animation.Elastic,
            animation.Rotate,
            animation.FlyIn,
            animation.ColorGlow,
            animation.SpeedMultiplier,
            animation.JitterPixels,
            animation.JitterDegrees,
            animation.FadeOutMs,
            animation.Perspective3D,
            animation.PerspectiveYawMax,
            animation.PerspectivePitchMax,
            animation.PerspectiveRollMax,
            animation.PerspectiveStrength,
            animation.FloatAmplitude,
            animation.FloatSpeed,
            animation.ShakeAmplitude,
            animation.PerspectiveDirection,
            animation.MotionMode,
            animation.ExitEffect);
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
        /// Pages out an idle working set without releasing committed memory.
        /// Called only when no lyric/preview surface is on screen.
        /// </summary>
        internal static void TrimWorkingSet() =>
            SetProcessWorkingSetSize(GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1));
    }

    private static LyricLine CreatePreviewLine(string text, string? translation)
    {
        var unitCount = Math.Clamp((int)Math.Ceiling(text.Length / 2.0), 3, 5);
        unitCount = Math.Min(unitCount, text.Length);

        var units = new List<LyricUnit>(unitCount);
        var baseLength = text.Length / unitCount;
        var remainder = text.Length % unitCount;
        var offset = 0;
        for (var index = 0; index < unitCount; index++)
        {
            var length = baseLength + (index < remainder ? 1 : 0);
            if (length <= 0)
            {
                continue;
            }

            units.Add(new LyricUnit(
                text.Substring(offset, length),
                TimeSpan.FromMilliseconds(index * PreviewUnitIntervalMs),
                false));
            offset += length;
        }

        return new LyricLine(TimeSpan.Zero, TimeSpan.FromSeconds(5), text, translation, units);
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
            DpiScale = dpiScale;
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

        public double DpiScale { get; }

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
        MotionMode MotionMode);
}
