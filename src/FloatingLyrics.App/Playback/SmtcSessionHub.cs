using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Infrastructure.NeteaseMemory;
using FloatingLyrics.Core.Netease;
using FloatingLyrics.Core.Netease.MemoryClock;
using FloatingLyrics.Core.Playback;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace FloatingLyrics.App.Playback;

/// <summary>
/// Owns the single SMTC session manager and 500 ms poll loop shared by the
/// lyrics engine and the taskbar widget. A tick reads every session once and
/// captures each distinct selected session once, handing the same sample
/// instance to every view that selected it.
/// </summary>
internal sealed class SmtcSessionHub : IAsyncDisposable
{
    private const int CoverCacheCapacity = 4;
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);

    private readonly List<SmtcPlaybackView> _views = [];
    private readonly object _viewsGate = new();
    private readonly NeteaseMemorySampler _sampler;

    // Last SMTC capture for the NetEase session; memory snapshots arrive on a
    // separate loop and are merged against this cached metadata (ADR-0003). The
    // volatile references publish these fields between the two loops.
    private volatile SmtcCapture? _lastNeteaseCapture;
    private volatile GlobalSystemMediaTransportControlsSession? _lastNeteaseSession;

    // Cover art is cached per track key; null entries are cached so a track
    // without a readable thumbnail is not retried every poll.
    private readonly Dictionary<string, byte[]?> _coverCache = new(StringComparer.Ordinal);
    private readonly Queue<string> _coverOrder = new();

    private CancellationTokenSource? _cancellation;
    private Task? _loop;
    private Task? _stopTask;
    private bool _disposed;

    // The last capture failure already logged; a successful capture clears it.
    private string? _loggedCaptureFailure;

    // The last set of session identifiers logged while no NetEase match existed.
    private string? _loggedSessionIds;

    // The last clock source already logged; source switches are logged once.
    private ClockSource? _lastLoggedSource;

    internal SmtcSessionHub(bool memoryClockEnabled = true)
    {
        _sampler = new NeteaseMemorySampler(memoryClockEnabled);
        _sampler.SnapshotHit += OnMemorySnapshot;
        _sampler.ThirtyTwoBitDetected += () => ThirtyTwoBitDetected?.Invoke();
    }

    /// <summary>Raised once per run when the sampler detects a 32-bit NetEase client.</summary>
    internal event Action? ThirtyTwoBitDetected;

    /// <summary>Enables or disables the NetEase memory clock without restarting the SMTC loop.</summary>
    internal void SetMemoryClockEnabled(bool enabled) => _sampler.SetEnabled(enabled);

    internal SmtcPlaybackView CreateView(bool followAnyPlayer)
    {
        var view = new SmtcPlaybackView(this, followAnyPlayer);
        lock (_viewsGate)
        {
            _views.Add(view);
        }

        return view;
    }

    /// <summary>
    /// Starts the shared poll loop. Repeated calls (and calls after the hub was
    /// stopped) are no-ops.
    /// </summary>
    internal Task StartAsync(CancellationToken cancellationToken = default)
    {
        // App-lifetime hub: once the last view disposed it (see StopLoopAsync),
        // it is not restartable.
        lock (_viewsGate)
        {
            if (_disposed || _loop is not null || _stopTask is not null || _views.Count == 0)
            {
                return Task.CompletedTask;
            }

            var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _cancellation = cancellation;
            _loop = Task.Run(() => PollLoopAsync(cancellation.Token), CancellationToken.None);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Removes a view and stops the poll loop once no view remains.
    /// </summary>
    internal async ValueTask UnregisterAsync(SmtcPlaybackView view)
    {
        bool last;
        lock (_viewsGate)
        {
            _views.Remove(view);
            last = _views.Count == 0;
        }

        if (last)
        {
            await StopLoopAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        lock (_viewsGate)
        {
            _disposed = true;
        }

        await StopLoopAsync().ConfigureAwait(false);
        _sampler.Dispose();
    }

    private Task StopLoopAsync()
    {
        lock (_viewsGate)
        {
            if (_stopTask is null)
            {
                var cancellation = _cancellation;
                var loop = _loop;
                _cancellation = null;
                _loop = null;
                cancellation?.Cancel();
                _stopTask = AwaitLoopAsync(loop, cancellation);
            }

            return _stopTask;
        }
    }

    private static async Task AwaitLoopAsync(Task? loop, CancellationTokenSource? cancellation)
    {
        if (loop is not null)
        {
            try
            {
                await loop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Cancellation is the normal shutdown path.
            }
        }

        cancellation?.Dispose();
    }

    private async Task PollLoopAsync(CancellationToken cancellationToken)
    {
        GlobalSystemMediaTransportControlsSessionManager? manager = null;
        var failing = false;

        while (!cancellationToken.IsCancellationRequested)
        {
            string? failure = null;

            if (manager is null)
            {
                try
                {
                    manager = await GlobalSystemMediaTransportControlsSessionManager
                        .RequestAsync()
                        .AsTask(cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    failure = $"session manager request failed ({Describe(ex)})";
                }
            }

            if (manager is not null && failure is null)
            {
                IReadOnlyList<GlobalSystemMediaTransportControlsSession>? sessions = null;
                try
                {
                    sessions = manager.GetSessions();
                }
                catch (Exception ex)
                {
                    // A manager whose handle is stale must be acquired again.
                    manager = null;
                    failure = $"session manager unavailable ({Describe(ex)})";
                }

                if (sessions is not null)
                {
                    try
                    {
                        await DeliverAsync(sessions, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        // Per-view capture failures are handled inside DeliverAsync;
                        // anything reaching here breaks the whole poll.
                        failure = $"sample read failed ({Describe(ex)})";
                    }
                }
            }

            if (failure is null)
            {
                if (failing)
                {
                    AppLog.Info("SMTC polling recovered.");
                    failing = false;
                }
            }
            else
            {
                if (!failing)
                {
                    AppLog.Warn($"SMTC poll failed: {failure}");
                    failing = true;
                }

                EmitToAll(null);
                _sampler.SetSessionActive(false);
            }

            try
            {
                await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task DeliverAsync(
        IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions,
        CancellationToken cancellationToken)
    {
        var views = SnapshotViews();
        var entries = Inspect(sessions, out var matchedNetease);
        _sampler.SetSessionActive(matchedNetease);
        if (!matchedNetease)
        {
            _lastNeteaseCapture = null;
            _lastNeteaseSession = null;
        }

        if (!matchedNetease && views.Any(view => !view.FollowAnyPlayer))
        {
            LogUnmatchedSessions(sessions);
        }

        var infos = new SmtcSessionInfo[entries.Length];
        for (var index = 0; index < entries.Length; index++)
        {
            infos[index] = entries[index].Info;
        }

        // Views with the same selected index share one capture and one sample.
        var groups = new Dictionary<int, List<SmtcPlaybackView>>();
        foreach (var view in views)
        {
            var selected = SmtcSessionSelection.Select(infos, view.FollowAnyPlayer);
            view.SelectedSession = selected >= 0 ? entries[selected].Session : null;
            if (selected < 0)
            {
                EmitView(view, null);
                continue;
            }

            if (!groups.TryGetValue(selected, out var group))
            {
                group = [];
                groups[selected] = group;
            }

            group.Add(view);
        }

        var captureFailed = false;
        foreach (var (selected, group) in groups)
        {
            PlaybackSample sample;
            try
            {
                sample = await CaptureAsync(entries[selected], group, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // A broken capture must not discard samples for other views.
                captureFailed = true;
                var failure = $"sample read failed ({Describe(ex)})";
                if (!string.Equals(failure, _loggedCaptureFailure, StringComparison.Ordinal))
                {
                    _loggedCaptureFailure = failure;
                    AppLog.Warn($"SMTC poll failed: {failure}");
                }

                foreach (var view in group)
                {
                    EmitView(view, null);
                }

                continue;
            }

            foreach (var view in group)
            {
                EmitView(view, sample);
            }
        }

        if (!captureFailed)
        {
            // Re-arm the failure log once a full poll captured cleanly.
            if (_loggedCaptureFailure is not null)
            {
                _loggedCaptureFailure = null;
                AppLog.Info("SMTC capture recovered.");
            }
        }
    }

    private static SessionEntry[] Inspect(
        IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions,
        out bool matchedNetease)
    {
        var entries = new SessionEntry[sessions.Count];
        var matched = false;

        for (var index = 0; index < sessions.Count; index++)
        {
            var session = sessions[index];
            var isNetease = NeteaseSessionFilter.IsNetease(session.SourceAppUserModelId);

            // Matched-ness ignores readability, exactly like the old watcher:
            // a broken NetEase session still suppresses the "no match" log.
            matched |= isNetease;

            SmtcSessionInfo info;
            GlobalSystemMediaTransportControlsSessionPlaybackInfo? playback = null;
            GlobalSystemMediaTransportControlsSessionTimelineProperties? timeline = null;
            try
            {
                playback = session.GetPlaybackInfo();
                timeline = session.GetTimelineProperties();
                info = new SmtcSessionInfo(
                    isNetease,
                    true,
                    playback.PlaybackStatus
                        == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
                    timeline.LastUpdatedTime);
            }
            catch (Exception ex)
            {
                AppLog.Warn($"SMTC session inspection failed: {ex.GetType().Name}: {ex.Message}");
                info = new SmtcSessionInfo(isNetease, false, false, default);
            }

            entries[index] = new SessionEntry(session, info, playback, timeline);
        }

        matchedNetease = matched;
        return entries;
    }

    private async Task<PlaybackSample> CaptureAsync(
        SessionEntry entry,
        IReadOnlyList<SmtcPlaybackView> targets,
        CancellationToken cancellationToken)
    {
        var session = entry.Session;
        var media = await session
            .TryGetMediaPropertiesAsync()
            .AsTask(cancellationToken)
            .ConfigureAwait(false);

        // Playback state and timeline were read once during inspection; reuse
        // them instead of querying the same session again for the same tick.
        var playback = entry.Playback!;
        var timeline = entry.Timeline!;

        // The taskbar progress already anchors on this timestamp; the lyrics clock
        // must use the same instant so both clocks agree.
        var sampledAt = DateTimeOffset.Now;
        var playing = playback.PlaybackStatus
            == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        var position = ResolvePosition(timeline, playing, sampledAt);

        var title = media.Title ?? string.Empty;
        var artist = media.Artist ?? string.Empty;
        var duration = Clamp(timeline.EndTime);
        var sourceId = session.SourceAppUserModelId ?? string.Empty;

        // The session hub is the single producer of the clock verdict and the
        // sticky track fingerprint; the engine and widget only consume them.
        var trackKey = TrackFingerprint.Create(title, artist);

        var transition = false;
        foreach (var view in targets)
        {
            // A view that already logged this track stays quiet; when both views
            // share the capture, one transition line covers both.
            transition |= view.NoteTrack(trackKey);
        }

        if (transition)
        {
            AppLog.Info(
                $"SMTC track: '{title}' - '{artist}' (duration {duration.TotalSeconds:F0}s, {playback.PlaybackStatus}, source={sourceId}).");
        }

        var coverBytes = await ResolveCoverAsync(media, trackKey, cancellationToken)
            .ConfigureAwait(false);

        var controls = playback.Controls;
        var capture = new SmtcCapture(
            entry.Info.IsNetease,
            title,
            artist,
            duration,
            position,
            playing,
            timeline.LastUpdatedTime,
            sourceId,
            trackKey,
            new PlaybackCapabilities(
                controls?.IsPreviousEnabled == true,
                controls?.IsPlayPauseToggleEnabled == true,
                controls?.IsNextEnabled == true),
            coverBytes);

        if (entry.Info.IsNetease)
        {
            _lastNeteaseCapture = capture;
            _lastNeteaseSession = session;
        }

        // The memory clock only applies to the NetEase session; a non-NetEase
        // view must never see a stale NetEase snapshot merged into its sample.
        var memory = entry.Info.IsNetease ? _sampler.Latest : null;
        return BuildSample(capture, memory, sampledAt);
    }

    /// <summary>
    /// Merges the cached SMTC capture with the latest memory snapshot through the
    /// Core arbiter and builds the sample handed to every view.
    /// </summary>
    private PlaybackSample BuildSample(SmtcCapture capture, MemoryClockSnapshot? memory, DateTimeOffset sampledAt)
    {
        var verdict = PlaybackArbiter.Arbitrate(new PlaybackInputs(
            capture.IsNetease,
            capture.Duration,
            capture.Position,
            capture.IsPlaying,
            capture.LastUpdated,
            memory,
            sampledAt));

        var asOf = verdict.AsOf == default ? sampledAt : verdict.AsOf;
        return new PlaybackSample(
            capture.Title,
            capture.Artist,
            verdict.Duration,
            verdict.Position,
            verdict.IsPlaying,
            asOf,
            capture.SourceId,
            capture.Capabilities,
            verdict.Source,
            capture.Fingerprint,
            capture.CoverBytes,
            _sampler.Diagnostics,
            capture.Position,
            capture.Duration,
            capture.LastUpdated == default ? null : capture.LastUpdated);
    }

    private void OnMemorySnapshot()
    {
        if (_disposed)
        {
            return;
        }

        var capture = _lastNeteaseCapture;
        var neteaseSession = _lastNeteaseSession;
        if (capture is null || neteaseSession is null)
        {
            return;
        }

        // The memory loop runs on its own background thread; merge its fresh
        // snapshot against the last SMTC metadata and replay it only to the
        // views following this NetEase session. Other views keep their own sample.
        var sample = BuildSample(capture, _sampler.Latest, DateTimeOffset.Now);
        foreach (var view in SnapshotViews())
        {
            if (NetEaseMemoryDelivery.ReceivesNetEaseMemory(view.SelectedSession, neteaseSession))
            {
                EmitView(view, sample);
            }
        }
    }

    /// <summary>
    /// Reads the thumbnail for a track and caches the bytes (including a null
    /// result) so every view and poll reuses one read. The cache is a small LRU
    /// because the widget and the overlay may follow different tracks.
    /// </summary>
    private async Task<byte[]?> ResolveCoverAsync(
        GlobalSystemMediaTransportControlsSessionMediaProperties media,
        string trackKey,
        CancellationToken cancellationToken)
    {
        if (_coverCache.TryGetValue(trackKey, out var cached))
        {
            return cached;
        }

        byte[]? coverBytes = null;
        var thumbnail = media.Thumbnail;
        if (thumbnail is not null)
        {
            try
            {
                using var stream = await thumbnail
                    .OpenReadAsync()
                    .AsTask(cancellationToken)
                    .ConfigureAwait(false);
                if (stream.Size > 0)
                {
                    var buffer = new byte[(int)stream.Size];
                    using var input = stream.GetInputStreamAt(0);
                    using var reader = new DataReader(input);
                    var loaded = (int)await reader
                        .LoadAsync((uint)buffer.Length)
                        .AsTask(cancellationToken)
                        .ConfigureAwait(false);
                    if (loaded != buffer.Length)
                    {
                        Array.Resize(ref buffer, loaded);
                    }

                    reader.ReadBytes(buffer);
                    coverBytes = buffer;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // Cover art is optional; a failed read must not break playback polling.
                AppLog.Warn($"SMTC cover read failed: {Describe(ex)}");
                coverBytes = null;
            }
        }

        _coverCache[trackKey] = coverBytes;
        _coverOrder.Enqueue(trackKey);
        while (_coverOrder.Count > CoverCacheCapacity)
        {
            _coverCache.Remove(_coverOrder.Dequeue());
        }

        return coverBytes;
    }

    internal async Task<bool> TryControlAsync(
        SmtcPlaybackView view,
        Func<GlobalSystemMediaTransportControlsSession, IAsyncOperation<bool>> operation,
        string operationName,
        CancellationToken cancellationToken)
    {
        var session = view.SelectedSession;
        if (session is null)
        {
            return false;
        }

        try
        {
            return await operation(session)
                .AsTask(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"SMTC {operationName} failed: {Describe(ex)}");
            return false;
        }
    }

    private SmtcPlaybackView[] SnapshotViews()
    {
        lock (_viewsGate)
        {
            return _views.ToArray();
        }
    }

    private void EmitToAll(PlaybackSample? sample)
    {
        foreach (var view in SnapshotViews())
        {
            EmitView(view, sample);
        }
    }

    private void EmitView(SmtcPlaybackView view, PlaybackSample? sample)
    {
        LogClockSourceTransition(sample);
        view.Emit(sample);
    }

    /// <summary>Logs one line per clock-source switch, not per sample tick.</summary>
    private void LogClockSourceTransition(PlaybackSample? sample)
    {
        var source = sample?.Source;
        if (source == _lastLoggedSource)
        {
            return;
        }

        _lastLoggedSource = source;
        if (sample is not null)
        {
            AppLog.Info($"Clock source: {sample.Source}.");
        }
    }

    private void LogUnmatchedSessions(
        IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions)
    {
        var ids = sessions.Count == 0
            ? "<none>"
            : string.Join(
                ", ",
                sessions.Select(session =>
                    string.IsNullOrWhiteSpace(session.SourceAppUserModelId)
                        ? "<unknown>"
                        : session.SourceAppUserModelId));
        if (string.Equals(ids, _loggedSessionIds, StringComparison.Ordinal))
        {
            return;
        }

        _loggedSessionIds = ids;
        AppLog.Info($"SMTC sessions without a NetEase match: {ids}");
    }

    /// <summary>
    /// Projects the reported position forward to <paramref name="sampledAt"/>, since
    /// <c>timeline.Position</c> is only valid as of <c>timeline.LastUpdatedTime</c>.
    /// </summary>
    private static TimeSpan ResolvePosition(
        GlobalSystemMediaTransportControlsSessionTimelineProperties timeline,
        bool isPlaying,
        DateTimeOffset sampledAt)
    {
        var reported = Clamp(timeline.Position);

        // NetEase often exposes an empty 0/0 timeline; the arbiter marks that
        // sample no-progress and the clock freezes rather than trusting the
        // meaningless sample position.
        if (timeline.Position == TimeSpan.Zero && timeline.EndTime == TimeSpan.Zero)
        {
            return reported;
        }

        var lastUpdated = timeline.LastUpdatedTime;
        if (lastUpdated == default)
        {
            return reported;
        }

        // WinRT projects the timeline timestamp as a UTC DateTimeOffset; normalize
        // anyway so the sample age is timezone independent.
        var updatedAt = lastUpdated.ToUniversalTime();
        return PlaybackPosition.Project(reported, isPlaying, updatedAt, sampledAt);
    }

    private static TimeSpan Clamp(TimeSpan value) => value < TimeSpan.Zero ? TimeSpan.Zero : value;

    private static string Describe(Exception exception) =>
        $"{exception.GetType().Name}: {exception.Message}";

    private readonly record struct SessionEntry(
        GlobalSystemMediaTransportControlsSession Session,
        SmtcSessionInfo Info,
        GlobalSystemMediaTransportControlsSessionPlaybackInfo? Playback,
        GlobalSystemMediaTransportControlsSessionTimelineProperties? Timeline);

    /// <summary>SMTC-side metadata cached for the NetEase session so a memory
    /// snapshot arriving on the separate loop can be merged without a second
    /// SMTC read.</summary>
    private sealed record SmtcCapture(
        bool IsNetease,
        string Title,
        string Artist,
        TimeSpan Duration,
        TimeSpan Position,
        bool IsPlaying,
        DateTimeOffset LastUpdated,
        string SourceId,
        string Fingerprint,
        PlaybackCapabilities Capabilities,
        byte[]? CoverBytes);
}
