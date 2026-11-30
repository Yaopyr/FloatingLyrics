using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Placement;

namespace FloatingLyrics.App.Overlay;

/// <summary>
/// Owns one transparent <see cref="LyricLineWindow"/> per visible lyric line,
/// turns scheduler events into per-unit pop animations, and keeps every window
/// inside a configured monitor work area. It also applies the combined
/// user/fullscreen visibility state and adapts to display topology changes.
/// </summary>
public sealed class OverlayManager : IDisposable
{
    private const double WindowPadding = 120;
    private const double MinFontScale = 0.5;
    private const double TranslationScale = 0.55;
    private const double TranslationOpacity = 0.85;
    private const int PreviewUnitIntervalMs = 120;

    private readonly MonitorService _monitors;
    private readonly GlyphBitmapCache _cache;
    private readonly ConfigService _config;
    private readonly LineStyleFactory _styleFactory = new();
    private readonly Random _random = new();
    private readonly Dictionary<int, VisibleLine> _lines = new();
    private readonly Dictionary<LyricLineWindow, PixelRect> _fading = new();
    private readonly List<DispatcherTimer> _previewTimers = new();
    private readonly DispatcherTimer _monitorRefreshTimer;
    private readonly DispatcherTimer _idleTrimTimer;
    private VisibleLine? _previewLine;
    private string _glyphFontFamily;
    private string _glyphWeight;
    private string _displayDpiSignature;
    private bool _userVisible = true;
    private bool _fullscreenHidden;
    private bool _disposed;

    public OverlayManager(MonitorService monitors, GlyphBitmapCache cache, ConfigService config)
    {
        _monitors = monitors ?? throw new ArgumentNullException(nameof(monitors));
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _config = config ?? throw new ArgumentNullException(nameof(config));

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
            preview.Visual.SetMotionEnabled(false);
            if (animate)
            {
                BeginFade(preview.Window, preview.Anchor, preview.Visual, animate: true);
            }
            else
            {
                CloseWindow(preview.Window);
            }
        }

        if (!animate)
        {
            foreach (var window in _fading.Keys.ToList())
            {
                CloseWindow(window);
            }

            _fading.Clear();
        }

        // The exit animation decides whether the ambient drift keeps running
        // (dust) or freezes first (the other effects).
        var fading = _lines.Values.Select(line => (line.Window, line.Anchor, line.Visual)).ToList();
        _lines.Clear();
        foreach (var (window, anchor, visual) in fading)
        {
            BeginFade(window, anchor, visual, animate);
        }
    }

    public bool IsUserVisible => _userVisible;

    /// <summary>True while the overlay is hidden because a fullscreen app is active.</summary>
    public bool IsFullscreenHidden => !_disposed && _fullscreenHidden;

    public void SetUserVisible(bool visible)
    {
        if (_disposed || _userVisible == visible)
        {
            return;
        }

        _userVisible = visible;
        ApplyVisibilityToAll();
    }

    public void SetFullscreenHidden(bool hidden)
    {
        if (_disposed || _fullscreenHidden == hidden)
        {
            return;
        }

        _fullscreenHidden = hidden;
        ApplyVisibilityToAll();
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
            BeginFade(_previewLine.Window, _previewLine.Anchor, _previewLine.Visual, animate: true);
            _previewLine = null;
        }

        var monitor = PickMonitor();
        if (monitor is null)
        {
            return;
        }

        var line = CreatePreviewLine(text.Trim(), translation);
        var prepared = Prepare(line, 0, monitor, anchorOverride: null, reservedAnchor: previousAnchor);
        var visible = new VisibleLine(0, line, prepared.Window, prepared.Visual, prepared.Anchor, monitor.DpiScale);
        _previewLine = visible;

        prepared.Window.Show();
        prepared.Window.PlaceAt(prepared.Anchor);
        ApplyVisibility(prepared.Window);
        ApplyMotion(visible);
        PrepareDust(prepared.Visual);

        // The first unit is due at once; the rest follow one every 120 ms.
        var unitIndex = 0;
        if (line.Units.Count > 0)
        {
            prepared.Visual.Pop(0, animate: true);
            visible.ShownUnitCount = 1;
            unitIndex = 1;
        }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(PreviewUnitIntervalMs) };
        timer.Tick += (_, _) =>
        {
            if (_disposed || !ReferenceEquals(_previewLine, visible) || unitIndex >= line.Units.Count)
            {
                timer.Stop();
                _previewTimers.Remove(timer);
                return;
            }

            prepared.Visual.Pop(unitIndex, animate: true);
            visible.ShownUnitCount = Math.Max(visible.ShownUnitCount, unitIndex + 1);
            unitIndex++;
        };
        _previewTimers.Add(timer);
        timer.Start();

        prepared.Visual.ShowTranslation();
    }

    /// <summary>Closes or fades only the preview window; real lyrics are untouched.</summary>
    public void StopPreview()
    {
        if (_disposed || _previewLine is null)
        {
            return;
        }

        StopPreviewTimers();
        var preview = _previewLine;
        _previewLine = null;
        BeginFade(preview.Window, preview.Anchor, preview.Visual, animate: true);
        ClearIdleGlyphCache();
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

        _cache.Clear();
        AppLog.Info("Glyph cache cleared while the overlay is idle.");

        // Fade-out windows still reference their bitmaps; collect once they are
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
        _monitors.Changed -= OnMonitorsChanged;
        _monitorRefreshTimer.Stop();
        _monitorRefreshTimer.Tick -= OnMonitorRefreshTick;
        _idleTrimTimer.Stop();
        _idleTrimTimer.Tick -= OnIdleTrimTick;
        StopPreviewTimers();

        if (_previewLine is not null)
        {
            CloseWindow(_previewLine.Window);
            _previewLine = null;
        }

        foreach (var line in _lines.Values)
        {
            CloseWindow(line.Window);
        }

        _lines.Clear();

        foreach (var window in _fading.Keys)
        {
            CloseWindow(window);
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
            CloseWindow(existing.Window);
        }

        var monitor = PickMonitor();
        if (monitor is null)
        {
            return;
        }

        var line = document.Lines[lineIndex];
        var prepared = Prepare(line, lineIndex, monitor, anchorOverride: null);
        var visible = new VisibleLine(
            lineIndex,
            line,
            prepared.Window,
            prepared.Visual,
            prepared.Anchor,
            monitor.DpiScale);

        _lines[lineIndex] = visible;
        prepared.Window.Show();
        prepared.Window.PlaceAt(prepared.Anchor);
        ApplyVisibility(prepared.Window);
        ApplyMotion(visible);
        PrepareDust(prepared.Visual);

        if (!animate)
        {
            var due = line.Units.Count(unit => unit.AppearAt <= line.Start);
            ShowUnitsStatically(visible, due);
        }

        prepared.Visual.ShowTranslation();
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

            visible.Visual.Pop(unitIndex, animate);
            visible.ShownUnitCount = Math.Max(visible.ShownUnitCount, unitIndex + 1);
        }
    }

    private void HideLine(int lineIndex)
    {
        if (!_lines.Remove(lineIndex, out var visible))
        {
            return;
        }

        BeginFade(visible.Window, visible.Anchor, visible.Visual, animate: true);
    }

    private void Rebuild(VisibleLine visible, MonitorInfo? monitor, bool preserveAnchor)
    {
        var target = monitor ?? PickMonitor();
        if (target is null)
        {
            _lines.Remove(visible.LineIndex);
            CloseWindow(visible.Window);
            return;
        }

        _lines.Remove(visible.LineIndex);
        var prepared = Prepare(
            visible.Line,
            visible.LineIndex,
            target,
            preserveAnchor ? visible.Anchor : null);
        CloseWindow(visible.Window);

        var replacement = new VisibleLine(
            visible.LineIndex,
            visible.Line,
            prepared.Window,
            prepared.Visual,
            prepared.Anchor,
            target.DpiScale)
        {
            ShownUnitCount = visible.ShownUnitCount,
        };

        _lines[replacement.LineIndex] = replacement;
        prepared.Window.Show();
        prepared.Window.PlaceAt(prepared.Anchor);
        ApplyVisibility(prepared.Window);
        ApplyMotion(replacement);
        PrepareDust(prepared.Visual);
        ShowUnitsStatically(replacement, replacement.ShownUnitCount);
        prepared.Visual.ShowTranslation();
    }

    private void RebuildPreview(VisibleLine preview, IReadOnlyList<MonitorInfo> eligible)
    {
        var containing = FindContainingMonitor(preview.Anchor, eligible);
        var target = containing ?? PickMonitor();
        if (target is null)
        {
            _previewLine = null;
            CloseWindow(preview.Window);
            return;
        }

        StopPreviewTimers();
        var prepared = Prepare(
            preview.Line,
            0,
            target,
            containing is not null ? preview.Anchor : null);
        CloseWindow(preview.Window);

        var replacement = new VisibleLine(
            0,
            preview.Line,
            prepared.Window,
            prepared.Visual,
            prepared.Anchor,
            target.DpiScale)
        {
            ShownUnitCount = preview.ShownUnitCount,
        };

        _previewLine = replacement;
        prepared.Window.Show();
        prepared.Window.PlaceAt(prepared.Anchor);
        ApplyVisibility(prepared.Window);
        ApplyMotion(replacement);
        PrepareDust(prepared.Visual);
        ShowUnitsStatically(replacement, replacement.ShownUnitCount);
        prepared.Visual.ShowTranslation();
    }

    private PreparedLine Prepare(
        LyricLine line,
        int lineIndex,
        MonitorInfo monitor,
        PixelRect? anchorOverride,
        PixelRect? reservedAnchor = null)
    {
        var config = _config.Current;
        var dpiScale = monitor.DpiScale > 0 ? monitor.DpiScale : 1.0;
        var animation = new AnimationSettings(
            config.Animation.Elastic,
            config.Animation.Rotate,
            config.Animation.FlyIn,
            config.Animation.ColorGlow,
            config.Animation.SpeedMultiplier,
            config.Animation.JitterPixels,
            config.Animation.JitterDegrees,
            config.Animation.FadeOutMs,
            config.Animation.Perspective3D,
            config.Animation.PerspectiveYawMax,
            config.Animation.PerspectivePitchMax,
            config.Animation.PerspectiveRollMax,
            config.Animation.PerspectiveStrength,
            config.Animation.FloatAmplitude,
            config.Animation.FloatSpeed,
            config.Animation.ShakeAmplitude,
            config.Animation.PerspectiveDirection,
            config.Animation.MotionMode,
            config.Animation.ExitEffect);
        var translation = config.Lyrics.ShowTranslation && !string.IsNullOrWhiteSpace(line.Translation)
            ? new TranslationStyle(TranslationScale, TranslationOpacity)
            : null;

        var style = _styleFactory.Create(config, lineIndex, dpiScale, _random);
        var visual = new LyricLineVisual(line, style, _cache, animation, translation);

        var maxWidth = monitor.WorkArea.Width * config.Layout.MaxWidthRatio;
        var windowWidth = (visual.ContentSize.Width + WindowPadding * 2) * dpiScale;
        if (maxWidth > 0 && windowWidth > maxWidth)
        {
            var ratio = Math.Clamp(maxWidth / windowWidth, MinFontScale, 1.0);
            if (ratio < 1.0)
            {
                style = style with { FontSize = style.FontSize * ratio };
                visual = new LyricLineVisual(line, style, _cache, animation, translation);
            }
        }

        var window = new LyricLineWindow(visual, WindowPadding);
        var anchor = anchorOverride is { } preferred
            ? FitAnchor(preferred, visual, monitor, dpiScale, config, reservedAnchor)
            : PlaceWindow(visual, monitor, dpiScale, config, reservedAnchor);

        return new PreparedLine(window, visual, anchor);
    }

    private PixelRect FitAnchor(
        PixelRect preferred,
        LyricLineVisual visual,
        MonitorInfo monitor,
        double dpiScale,
        AppConfig config,
        PixelRect? reservedAnchor)
    {
        var width = (visual.ContentSize.Width + WindowPadding * 2) * dpiScale;
        var height = (visual.ContentSize.Height + WindowPadding * 2) * dpiScale;
        var clamped = ClampInto(new PixelRect(preferred.X, preferred.Y, width, height), monitor.WorkArea);

        // When the rebuilt window no longer fits at the old anchor, fall back to
        // a fresh random placement inside the monitor instead of clipping it.
        return clamped.Width + 0.5 >= width && clamped.Height + 0.5 >= height
            ? clamped
            : PlaceWindow(visual, monitor, dpiScale, config, reservedAnchor);
    }

    private PixelRect PlaceWindow(
        LyricLineVisual visual,
        MonitorInfo monitor,
        double dpiScale,
        AppConfig config,
        PixelRect? reservedAnchor = null)
    {
        var width = (visual.ContentSize.Width + WindowPadding * 2) * dpiScale;
        var height = (visual.ContentSize.Height + WindowPadding * 2) * dpiScale;
        var margin = Math.Max(0, config.Layout.Margin) * dpiScale;
        var gap = Math.Max(0, config.Layout.Gap) * dpiScale;
        IReadOnlyList<PixelRect> occupied = config.Layout.AvoidOverlap
            ? _lines.Values
                .Select(line => line.Anchor)
                .Concat(_fading.Values)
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
            // existing lyric windows and retry on the next notification instead
            // of destroying them, but drop the synthetic preview.
            if (_previewLine is not null)
            {
                StopPreviewTimers();
                var preview = _previewLine;
                _previewLine = null;
                CloseWindow(preview.Window);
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
        foreach (var line in _lines.Values)
        {
            ApplyVisibility(line.Window);
            ApplyMotion(line);
        }

        foreach (var window in _fading.Keys)
        {
            ApplyVisibility(window);
        }

        if (_previewLine is not null)
        {
            ApplyVisibility(_previewLine.Window);
            ApplyMotion(_previewLine);
        }
    }

    private bool MotionAllowed => !_disposed && _userVisible && !_fullscreenHidden;

    private void ApplyMotion(VisibleLine line) => line.Visual.SetMotionEnabled(MotionAllowed);

    /// <summary>
    /// Rasterizes the line for the dust exit while its window is still
    /// transparent; other exit effects snapshot on demand.
    /// </summary>
    private void PrepareDust(LyricLineVisual visual)
    {
        var animation = _config.Current.Animation;
        var dustSelected = animation.ExitEffects is { Count: > 0 }
            ? animation.ExitEffects.Contains(ExitEffect.Dust)
            : animation.ExitEffect == ExitEffect.Dust;
        if (dustSelected)
        {
            visual.PrepareDustExit();
        }
    }

    private void ApplyVisibility(LyricLineWindow window)
    {
        if (!_userVisible || _fullscreenHidden)
        {
            window.Visibility = Visibility.Hidden;
            return;
        }

        if (!window.IsVisible)
        {
            window.Show();
        }

        window.Visibility = Visibility.Visible;
    }

    /// <summary>Picks one of the selected exit effects at random per line.</summary>
    private ExitEffect NextExitEffect()
    {
        var animation = _config.Current.Animation;
        var effects = animation.ExitEffects;
        return effects is { Count: > 0 }
            ? effects[_random.Next(effects.Count)]
            : animation.ExitEffect;
    }

    private void BeginFade(
        LyricLineWindow window, PixelRect anchor, LyricLineVisual? visual, bool animate)
    {
        var effect = NextExitEffect();
        var fadeMs = _config.Current.Animation.FadeOutMs;
        if (!animate || fadeMs <= 0)
        {
            CloseWindow(window);
            return;
        }

        if (_fading.ContainsKey(window))
        {
            return;
        }

        // Keep the fading window's anchor reserved so a newly placed line does
        // not land on top of it while it is still visible.
        _fading[window] = anchor;

        if (effect != ExitEffect.Fade && visual is not null)
        {
            var totalMs = visual.PlayExitAnimation(effect, fadeMs);
            if (totalMs > 0)
            {
                var timer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(totalMs + 20),
                };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    _fading.Remove(window);
                    CloseWindow(window);
                };
                timer.Start();
                return;
            }
        }

        var animation = new DoubleAnimation(0, TimeSpan.FromMilliseconds(fadeMs))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn },
        };
        animation.Completed += (_, _) =>
        {
            _fading.Remove(window);
            CloseWindow(window);
        };
        window.BeginAnimation(UIElement.OpacityProperty, animation);
    }

    private static void ShowUnitsStatically(VisibleLine visible, int count)
    {
        var limit = Math.Min(count, visible.Line.Units.Count);
        for (var index = 0; index < limit; index++)
        {
            visible.Visual.Pop(index, animate: false);
        }

        visible.ShownUnitCount = Math.Max(visible.ShownUnitCount, limit);
    }

    private static void CloseWindow(LyricLineWindow window)
    {
        window.BeginAnimation(UIElement.OpacityProperty, null);
        window.Opacity = 1;
        window.Close();
    }

    private void StopPreviewTimers()
    {
        foreach (var timer in _previewTimers)
        {
            timer.Stop();
        }

        _previewTimers.Clear();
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
        /// Called only when no lyric/preview window is on screen.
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

    private sealed class VisibleLine
    {
        public VisibleLine(
            int lineIndex,
            LyricLine line,
            LyricLineWindow window,
            LyricLineVisual visual,
            PixelRect anchor,
            double dpiScale)
        {
            LineIndex = lineIndex;
            Line = line;
            Window = window;
            Visual = visual;
            Anchor = anchor;
            DpiScale = dpiScale;
        }

        public int LineIndex { get; }

        public LyricLine Line { get; }

        public LyricLineWindow Window { get; }

        public LyricLineVisual Visual { get; }

        public PixelRect Anchor { get; }

        public double DpiScale { get; }

        public int ShownUnitCount { get; set; }
    }

    private sealed record PreparedLine(LyricLineWindow Window, LyricLineVisual Visual, PixelRect Anchor);
}
