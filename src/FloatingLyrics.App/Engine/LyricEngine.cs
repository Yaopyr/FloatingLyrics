using System.Windows.Threading;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.App.Cover;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Overlay;
using FloatingLyrics.App.Playback;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Cover;
using FloatingLyrics.Core.Lyrics;
using FloatingLyrics.Core.Lyrics.Arbitration;
using FloatingLyrics.Core.Matching;
using FloatingLyrics.Core.Playback;

namespace FloatingLyrics.App.Engine;

/// <summary>
/// Follows <see cref="IPlaybackWatcher"/> samples, resolves the current song
/// through the <see cref="LyricsResolver"/> arbitration over the enabled
/// providers, loads its lyrics and drives <see cref="LyricScheduler"/> events
/// into <see cref="OverlayManager"/>.
/// Watcher events arrive on a background thread and are marshalled to the UI
/// dispatcher; all overlay work stays there.
/// </summary>
public sealed class LyricEngine : IDisposable
{
    private const double OffsetEpsilon = 1e-6;

    private static readonly TimeSpan ResyncThreshold = TimeSpan.FromSeconds(1.5);

    // A failed load must not stay failed for the whole song: network hiccups
    // (TLS resets, timeouts) would otherwise leave the overlay silent until the
    // user manually rematches or restarts the app.
    private static readonly TimeSpan[] RetryDelays =
    [
        TimeSpan.FromSeconds(3),
        TimeSpan.FromSeconds(8),
        TimeSpan.FromSeconds(20),
        TimeSpan.FromSeconds(45),
    ];

    private const string WaitingStatus = "等待音乐播放";
    private const string MatchingStatus = "匹配歌曲…";
    private const string LoadedStatus = "歌词已加载";
    private const string NoLyricStatus = "无歌词";
    private const string FailedStatus = "加载失败";

    private readonly IPlaybackWatcher _watcher;
    private readonly LyricsResolver _resolver;
    private readonly LyricScheduler _scheduler;
    private readonly OverlayManager _overlay;
    private readonly ConfigService _config;
    private readonly LyricDocumentBuilder _builder = new();
    private readonly PlaybackClock _clock = new();
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _tickTimer;

    // The engine owns the current track's 封面调色板: it decodes/extracts the
    // sample's cover bytes off the UI thread, pushes the palette to the overlay
    // before the first line of a track is shown, and exposes the same value to
    // the settings stage and swatches through this source (null while nothing
    // is playing, the track has no cover or extraction failed).
    private readonly CoverPaletteSource _coverPaletteSource = new();
    private readonly CoverPaletteService _coverPaletteService;

    private CancellationTokenSource? _loadCancellation;
    private CancellationTokenSource? _paletteCancellation;
    private int _paletteGeneration;

    // Palette-ready task of the current track. The first load, a manual
    // rematch and a silent retry all wait on it, so no load path can show a
    // first line before the track's palette has been applied (or cleared).
    private Task? _paletteReady;
    private PlaybackSample? _currentSample;
    private string? _songKey;
    private LyricDocument? _document;
    private TimeSpan? _lastScheduled;
    private int _appliedMaxVisibleLines;
    private double _appliedSyncOffset;
    private string _status = WaitingStatus;
    private bool _paused;
    private bool _started;
    private bool _disposed;
    private int _retryAttempt;
    private DateTimeOffset _nextRetryAt;
    private bool _retryScheduled;

    public LyricEngine(
        IPlaybackWatcher watcher,
        LyricsResolver resolver,
        LyricScheduler scheduler,
        OverlayManager overlay,
        ConfigService config)
        : this(watcher, resolver, scheduler, overlay, config, new CoverPaletteService())
    {
    }

    /// <summary>
    /// Test seam: injects the cover palette pipeline so a test can hold the
    /// extraction open and observe how the lyrics load waits for it.
    /// </summary>
    internal LyricEngine(
        IPlaybackWatcher watcher,
        LyricsResolver resolver,
        LyricScheduler scheduler,
        OverlayManager overlay,
        ConfigService config,
        CoverPaletteService coverPaletteService)
    {
        _watcher = watcher ?? throw new ArgumentNullException(nameof(watcher));
        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        _scheduler = scheduler ?? throw new ArgumentNullException(nameof(scheduler));
        _overlay = overlay ?? throw new ArgumentNullException(nameof(overlay));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _coverPaletteService = coverPaletteService ?? throw new ArgumentNullException(nameof(coverPaletteService));

        _dispatcher = System.Windows.Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;

        // Dense lines can schedule several units within one 500 ms SMTC sample;
        // a fast timer lets each character pop on its own scheduled time.
        _tickTimer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(30),
        };
        _tickTimer.Tick += OnTickTimerTick;
    }

    public event Action<string>? StatusChanged;

    public string Status => _status;

    public bool IsPaused => _paused;

    public PlaybackSample? CurrentSample => _currentSample;

    /// <summary>
    /// The current track's 封面调色板 and its change notifications, raised on
    /// the UI thread; <see cref="ICoverPaletteSource.Current"/> is null when no
    /// palette is available. Shared with the settings stage and swatches.
    /// </summary>
    public ICoverPaletteSource CoverPaletteSource => _coverPaletteSource;

    public void Start()
    {
        if (_disposed || _started)
        {
            return;
        }

        _started = true;
        _appliedSyncOffset = _config.Current.Lyrics.SyncOffsetSeconds;
        _config.Changed += OnConfigChanged;
        _watcher.SampleReceived += OnWatcherSample;
        _tickTimer.Start();
        SetStatus(WaitingStatus);
        _ = StartWatcherAsync();
    }

    public void TogglePause()
    {
        Dispatch(() =>
        {
            if (_disposed)
            {
                return;
            }

            _paused = !_paused;
            _overlay.SetPlaybackActive(!_paused && _currentSample is { IsPlaying: true });
        });
    }

    public void RematchCurrentSong()
    {
        Dispatch(() =>
        {
            if (_disposed)
            {
                return;
            }

            var sample = _currentSample;
            var key = _songKey;
            if (sample is null || key is null)
            {
                return;
            }

            var song = new NowPlayingSong(sample.Title, sample.Artist, sample.Duration);
            _resolver.InvalidateCachedMatch(song);

            _document = null;
            _lastScheduled = null;
            ResetRetry();
            BeginLoad(sample.Title, sample.Artist, sample.Duration, key, paletteReady: _paletteReady);
        });
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _tickTimer.Stop();
        _tickTimer.Tick -= OnTickTimerTick;
        _watcher.SampleReceived -= OnWatcherSample;
        _config.Changed -= OnConfigChanged;
        CancelLoad();
        CancelPaletteWork();
        _document = null;
        _lastScheduled = null;

        try
        {
            // The watcher poll loop uses ConfigureAwait(false) and the sample
            // handler no longer touches the dispatcher, so a bounded wait here
            // cannot deadlock the UI thread.
            _watcher.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            AppLog.Error("Playback watcher failed to stop.", ex);
        }
    }

    private async Task StartWatcherAsync()
    {
        try
        {
            await _watcher.StartAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            AppLog.Error("Playback watcher failed to start.", ex);

            // The watcher loop is not running, so no session is being followed.
            // Keep the tray wording consistent with that state instead of
            // leaving a stale "load failed" message behind.
            SetStatus(WaitingStatus);
        }
    }

    private void OnWatcherSample(PlaybackSample? sample)
    {
        if (_disposed)
        {
            return;
        }

        Dispatch(() => HandleSample(sample));
    }

    private void HandleSample(PlaybackSample? sample)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            if (sample is null)
            {
                HandleNoPlayback();
                return;
            }

            _currentSample = sample;
            _overlay.SetPlaybackActive(sample.IsPlaying && !_paused);
            var key = sample.Fingerprint;
            if (!string.IsNullOrEmpty(key) && !string.Equals(key, _songKey, StringComparison.Ordinal))
            {
                _songKey = key;
                AppLog.Info(
                    $"Now playing: '{sample.Title}' - '{sample.Artist}' (duration {sample.Duration.TotalSeconds:F0}s, playing={sample.IsPlaying}, source={sample.SourceId}).");
                PrepareSongChange(sample);
            }

            UpdatePlayback(sample);
            MaybeRetry(sample);
        }
        catch (Exception ex)
        {
            AppLog.Error("Lyric engine sample handling failed.", ex);
            SetStatus(FailedStatus);
        }
    }

    private void HandleNoPlayback()
    {
        if (_currentSample is null && _songKey is null && _document is null)
        {
            // Normalize a stale failure status once playback has disappeared.
            CancelPaletteWork();
            _paletteReady = null;
            ApplyCoverPalette(null);
            SetStatus(WaitingStatus);
            return;
        }

        CancelLoad();
        CancelPaletteWork();
        _paletteReady = null;
        ApplyCoverPalette(null);
        ResetRetry();
        _currentSample = null;
        _songKey = null;
        _document = null;
        _lastScheduled = null;
        _clock.Reset();
        _overlay.SetPlaybackActive(false);
        _overlay.ClearAll();
        SetStatus(WaitingStatus);
    }

    private void PrepareSongChange(PlaybackSample sample)
    {
        ResetRetry();
        _document = null;
        _lastScheduled = null;
        _clock.Reset();
        _clock.TrackSong(sample.Duration);

        // Anchor before the load starts: a fully cached load can complete
        // synchronously, and its seek must not fall back to position zero.
        _clock.Update(
            new PlaybackSnapshot(sample.Position, sample.Duration, sample.IsPlaying, sample.SampledAt, sample.Source),
            sample.SampledAt);

        _overlay.ClearAll();

        // The palette is resolved alongside the lyrics so the very first line
        // of the new track already uses the new cover colours; a missing or
        // failed cover completes immediately with a null palette (manual
        // fallback) instead of delaying the lyrics. The task is kept so a
        // retry or rematch of this track gates its first line on the same
        // palette instead of showing manual or stale colours.
        _paletteReady = StartCoverPalette(sample);
        BeginLoad(sample.Title, sample.Artist, sample.Duration, _songKey!, paletteReady: _paletteReady);
    }

    private void BeginLoad(
        string title,
        string artist,
        TimeSpan duration,
        string key,
        bool silent = false,
        Task? paletteReady = null)
    {
        CancelLoad();

        var cancellation = new CancellationTokenSource();
        _loadCancellation = cancellation;
        if (!silent)
        {
            SetStatus(MatchingStatus);
        }

        _ = LoadAsync(title, artist, duration, key, cancellation, paletteReady);
    }

    private async Task LoadAsync(
        string title,
        string artist,
        TimeSpan duration,
        string key,
        CancellationTokenSource cancellation,
        Task? paletteReady)
    {
        var token = cancellation.Token;
        var song = new NowPlayingSong(title, artist, duration);

        try
        {
            var resolution = await _resolver.ResolveAsync(song, token).ConfigureAwait(true);
            if (!IsCurrent(key, token))
            {
                return;
            }

            foreach (var note in resolution.Notes)
            {
                AppLog.Warn($"Provider '{note.ProviderId}': {note.Reason}");
            }

            if (!resolution.Found || resolution.Payload is null)
            {
                SetLoadFailure(NoLyricStatus);
                return;
            }

            var payload = resolution.Payload;
            var document = _builder.Build(
                payload.Lrc,
                payload.TranslationLrc,
                payload.WordLyrics,
                payload.WordFormat);
            if (!IsCurrent(key, token))
            {
                return;
            }

            if (document.Lines.Count == 0)
            {
                SetLoadFailure(NoLyricStatus);
                return;
            }

            // Gate the first visible line on the palette: when the cover
            // resolves after the lyrics, wait for it here so the first line
            // never flashes the manual colours or the previous track's palette.
            if (paletteReady is not null)
            {
                try
                {
                    await paletteReady.ConfigureAwait(true);
                }
                catch (Exception ex)
                {
                    AppLog.Warn($"Cover palette task failed for '{title}' - '{artist}': {ex.GetType().Name}: {ex.Message}");
                }

                if (!IsCurrent(key, token))
                {
                    return;
                }
            }

            ApplyDocument(document);
            SetStatus(LoadedStatus);
            var levelLabel = resolution.Level == LyricGranularity.WordTimed ? "word-timed" : "line-timed";
            AppLog.Info(
                $"Lyrics loaded via provider '{resolution.ProviderId}' ({levelLabel}): {title} - {artist}.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // A newer song or shutdown superseded this load.
        }
        catch (Exception ex)
        {
            if (!IsCurrent(key, token))
            {
                return;
            }

            AppLog.Error($"Lyrics failed for {title} - {artist}.", ex);
            SetLoadFailure(FailedStatus);
        }
        finally
        {
            if (ReferenceEquals(_loadCancellation, cancellation))
            {
                _loadCancellation = null;
            }

            cancellation.Dispose();
        }
    }

    private void ApplyDocument(LyricDocument document)
    {
        ResetRetry();
        var maxVisibleLines = _config.Current.Layout.MaxVisibleLines;
        _document = document;
        _scheduler.Load(document, maxVisibleLines);
        _appliedMaxVisibleLines = maxVisibleLines;

        // LyricScheduler.Load resets silently, so make the overlay match the
        // fresh scheduler state before seeking to the current position.
        _overlay.ClearAll(animate: false);
        Reseek();
    }

    private void Reseek()
    {
        if (_document is null)
        {
            return;
        }

        SeekAt(_clock.GetPosition(DateTimeOffset.Now) + CurrentOffset());
    }

    private void UpdatePlayback(PlaybackSample sample)
    {
        var now = DateTimeOffset.Now;
        var snapshot = new PlaybackSnapshot(sample.Position, sample.Duration, sample.IsPlaying, sample.SampledAt, sample.Source);
        var clockSeek = _clock.Update(snapshot, sample.SampledAt);

        // Paused frames (user pause or a paused player) must not advance, pop or
        // reset anything; sparse SMTC sampling can also report a false seek there.
        if (!sample.IsPlaying || _paused || _document is null)
        {
            return;
        }

        var position = _clock.GetPosition(now) + CurrentOffset();

        // A backward jump while paused is not reported as a seek by the clock,
        // so also resync when the position diverges from the last scheduled one.
        var drifted = _lastScheduled is { } last
            && (position - last).Duration() > ResyncThreshold;

        if (clockSeek || drifted)
        {
            SeekAt(position);
        }
        else
        {
            TickAt(position);
        }
    }

    private void OnTickTimerTick(object? sender, EventArgs e)
    {
        if (_disposed || _paused || _document is null)
        {
            return;
        }

        if (_currentSample is not { IsPlaying: true })
        {
            return;
        }

        try
        {
            var now = DateTimeOffset.Now;
            var position = _clock.GetPosition(now) + CurrentOffset();

            // The scheduler only emits each event once, so a tick that lands
            // between SMTC samples is a no-op unless the position jumped.
            var drifted = _lastScheduled is { } last
                && (position - last).Duration() > ResyncThreshold;

            if (drifted)
            {
                SeekAt(position);
            }
            else
            {
                TickAt(position);
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Lyric engine tick failed.", ex);
        }
    }

    private void TickAt(TimeSpan position)
    {
        var document = _document;
        if (document is null)
        {
            return;
        }

        foreach (var lyricEvent in _scheduler.Tick(position))
        {
            _overlay.Handle(lyricEvent, document);
        }

        _lastScheduled = position;
        _appliedSyncOffset = _config.Current.Lyrics.SyncOffsetSeconds;
    }

    private void SeekAt(TimeSpan position)
    {
        var document = _document;
        if (document is null)
        {
            return;
        }

        // A clock resync that stays on the visible line must not reset the
        // overlay: the scheduler would emit Reset + LineShown, recreating the
        // line at a new random anchor and a new random 3D pose, which looks like
        // the whole sentence jumping. Let the next normal tick reveal any
        // remaining units instead.
        var current = _scheduler.LineIndexAt(position);
        var visible = _scheduler.VisibleLineIndices;
        if (current >= 0 && visible.Count == 1 && visible[0] == current)
        {
            AppLog.Info("Lyric resync stayed on the visible line; overlay preserved.");
            _lastScheduled = position;
            _appliedSyncOffset = _config.Current.Lyrics.SyncOffsetSeconds;
            return;
        }

        foreach (var lyricEvent in _scheduler.Seek(position))
        {
            _overlay.Handle(lyricEvent, document);
        }

        _lastScheduled = position;
        _appliedSyncOffset = _config.Current.Lyrics.SyncOffsetSeconds;
    }

    private void OnConfigChanged(AppConfig config)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            var maxVisibleLines = config.Layout.MaxVisibleLines;
            var linesChanged = _document is not null
                && maxVisibleLines != _appliedMaxVisibleLines;

            if (linesChanged)
            {
                _scheduler.Load(_document!, maxVisibleLines);
                _appliedMaxVisibleLines = maxVisibleLines;
                _overlay.ClearAll(animate: false);
                Reseek();
            }

            var offset = config.Lyrics.SyncOffsetSeconds;
            var offsetChanged = Math.Abs(offset - _appliedSyncOffset) > OffsetEpsilon;
            if (offsetChanged && !linesChanged && _document is not null)
            {
                Reseek();
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Lyric engine config change failed.", ex);
        }
    }

    private bool IsCurrent(string key, CancellationToken token) =>
        !_disposed
        && !token.IsCancellationRequested
        && string.Equals(_songKey, key, StringComparison.Ordinal);

    private TimeSpan CurrentOffset() =>
        TimeSpan.FromSeconds(_config.Current.Lyrics.SyncOffsetSeconds);

    /// <summary>
    /// Reports a load that produced no document. When the engine has no
    /// document (a failed rematch or a new song), any lines still on screen are
    /// stale, so close them before showing the status.
    /// </summary>
    private void SetLoadFailure(string status)
    {
        if (_document is null)
        {
            _overlay.ClearAll(animate: false);
            _lastScheduled = null;
        }

        SetStatus(status);
        ScheduleRetry();
    }

    /// <summary>
    /// Arms the next silent retry after a failed load. The delay grows so a
    /// short network outage recovers quickly without hammering the API.
    /// </summary>
    private void ScheduleRetry()
    {
        if (_retryAttempt >= RetryDelays.Length)
        {
            _retryScheduled = false;
            return;
        }

        _nextRetryAt = DateTimeOffset.Now + RetryDelays[_retryAttempt];
        _retryAttempt++;
        _retryScheduled = true;
    }

    private void ResetRetry()
    {
        _retryAttempt = 0;
        _retryScheduled = false;
    }

    /// <summary>
    /// Retries a failed load for the song that is still current. A retry only
    /// runs while that song is playing, no load is in flight and nothing is on
    /// screen yet; it stays silent so the tray status does not flicker. It
    /// waits on the current track's palette exactly like the first load, so a
    /// retried load that beats the cover extraction cannot flash its first line
    /// in manual colours.
    /// </summary>
    private void MaybeRetry(PlaybackSample sample)
    {
        if (!_retryScheduled
            || _document is not null
            || _loadCancellation is not null
            || _paused
            || !sample.IsPlaying
            || DateTimeOffset.Now < _nextRetryAt
            || _songKey is null)
        {
            return;
        }

        _retryScheduled = false;
        AppLog.Info(
            $"Retrying lyrics for '{sample.Title}' - '{sample.Artist}' (attempt {_retryAttempt}/{RetryDelays.Length}).");
        BeginLoad(sample.Title, sample.Artist, sample.Duration, _songKey, silent: true, paletteReady: _paletteReady);
    }

    private void SetStatus(string status)
    {
        if (string.Equals(_status, status, StringComparison.Ordinal))
        {
            return;
        }

        _status = status;

        var handlers = StatusChanged;
        if (handlers is null)
        {
            return;
        }

        foreach (var handler in handlers.GetInvocationList())
        {
            try
            {
                ((Action<string>)handler)(status);
            }
            catch (Exception ex)
            {
                // A failing subscriber (tray, settings) must not make the engine
                // look like the load itself failed.
                AppLog.Error("StatusChanged subscriber failed.", ex);
            }
        }
    }

    private void CancelLoad()
    {
        var cancellation = _loadCancellation;
        _loadCancellation = null;

        // The load task observes the token and disposes the source in its finally.
        cancellation?.Cancel();
    }

    /// <summary>
    /// Starts resolving the cover palette for the track that just became
    /// current. Cover bytes are decoded and extracted on a worker thread. The
    /// returned task completes once the palette has been applied (or cleared)
    /// on the UI thread; it completes immediately when the sample carries no
    /// cover bytes.
    /// <para>
    /// A track with a cover deliberately keeps the previous palette exposed
    /// until the new one resolves, so the settings swatches and stage do not
    /// flash the 演示封面调色板 on every song change; the overlay never uses it
    /// for the new track because its lines were cleared and its first line is
    /// gated on the returned task. A track without cover bytes clears the
    /// palette at once (it would resolve to none anyway), and a failed
    /// extraction clears it when it completes.
    /// </para>
    /// </summary>
    private Task StartCoverPalette(PlaybackSample sample)
    {
        CancelPaletteWork();

        var coverBytes = sample.CoverBytes;
        if (coverBytes is null || coverBytes.Length == 0)
        {
            ApplyCoverPalette(null);
            return Task.CompletedTask;
        }

        var cancellation = new CancellationTokenSource();
        _paletteCancellation = cancellation;
        var generation = ++_paletteGeneration;
        var key = _songKey!;
        return ComputeCoverPaletteAsync(key, coverBytes, cancellation, generation);
    }

    private async Task ComputeCoverPaletteAsync(
        string key,
        byte[] coverBytes,
        CancellationTokenSource cancellation,
        int generation)
    {
        try
        {
            var token = cancellation.Token;
            var palette = await Task.Run(
                () => _coverPaletteService.Get(key, coverBytes),
                token).ConfigureAwait(true);

            if (_disposed || token.IsCancellationRequested || generation != _paletteGeneration
                || !string.Equals(_songKey, key, StringComparison.Ordinal))
            {
                // A newer track (or shutdown) superseded this palette.
                return;
            }

            ApplyCoverPalette(palette);
        }
        catch (OperationCanceledException)
        {
            // A newer track or shutdown superseded this palette.
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Cover palette extraction failed for '{key}': {ex.GetType().Name}: {ex.Message}");
            if (!_disposed && generation == _paletteGeneration && string.Equals(_songKey, key, StringComparison.Ordinal))
            {
                ApplyCoverPalette(null);
            }
        }
        finally
        {
            if (ReferenceEquals(_paletteCancellation, cancellation))
            {
                _paletteCancellation = null;
            }

            cancellation.Dispose();
        }
    }

    private void CancelPaletteWork()
    {
        var cancellation = _paletteCancellation;
        _paletteCancellation = null;

        // The extraction task observes the token and disposes the source in its finally.
        cancellation?.Cancel();
    }

    /// <summary>
    /// Applies the current 封面调色板 on the UI thread: the overlay picks it up
    /// for the next prepared line, then the settings stage and swatches are
    /// notified through the palette source. Assigning the same palette is a
    /// no-op.
    /// </summary>
    private void ApplyCoverPalette(CoverPalette? palette)
    {
        if (Nullable.Equals(_coverPaletteSource.Current, palette))
        {
            return;
        }

        try
        {
            _overlay.SetCoverPalette(palette);
            _coverPaletteSource.Current = palette;
        }
        catch (Exception ex)
        {
            // A failing subscriber (settings stage, swatches) must not break
            // the lyric pipeline.
            AppLog.Error("Cover palette change propagation failed.", ex);
        }
    }

    private void Dispatch(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher ?? _dispatcher;
        if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            return;
        }

        if (dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            dispatcher.BeginInvoke(DispatcherPriority.Background, action);
        }
    }
}
