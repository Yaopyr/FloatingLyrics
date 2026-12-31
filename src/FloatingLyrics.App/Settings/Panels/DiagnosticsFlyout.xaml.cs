using System;
using System.Windows;
using System.Windows.Controls;
using FloatingLyrics.App.Engine;
using FloatingLyrics.App.Infrastructure.NeteaseMemory;
using FloatingLyrics.App.Playback;
using FloatingLyrics.App.Settings.Controls;
using FloatingLyrics.Core.Config;
using FloatingLyrics.Core.Playback;
using UserControl = System.Windows.Controls.UserControl;

namespace FloatingLyrics.App.Settings.Panels;

/// <summary>
/// The diagnostics flyout opened from the top-bar song capsule (design doc
/// section 10): the current song, the full match status, the read-only source
/// id, the rematch action, the sync offset (slider + numeric box + unit) and a
/// closable SMTC guidance banner. Writes go through
/// <see cref="SettingsSession.Update"/>; the <c>_syncing</c> guard keeps an
/// external config reload from writing the value back.
/// </summary>
public sealed partial class DiagnosticsFlyout : UserControl, IDisposable
{
    private const string SourceIdPlaceholder = "—";

    private SettingsSession? _session;
    private LyricEngine? _engine;
    private bool _syncing;
    private bool _disposed;

    public DiagnosticsFlyout()
    {
        InitializeComponent();

        NumericRow.Wire(SyncOffsetSlider, SyncOffsetBox);

        // NumericRow keeps the slider and the box in sync, so listening to the
        // slider covers edits made in either control.
        SyncOffsetSlider.ValueChanged += OnSyncOffsetChanged;

        SmtcGuideText.Text = DiagnosticsText.SmtcGuideMessage;
    }

    /// <summary>Raised when the user closes the SMTC guidance banner.</summary>
    internal event EventHandler? GuideDismissed;

    /// <summary>Raised when the user asks to restore the 歌词源 scope defaults.</summary>
    internal event EventHandler? ResetRequested;

    /// <summary>Binds the flyout to the settings session and the lyric engine.</summary>
    internal void Initialize(SettingsSession session, LyricEngine engine)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(engine);

        _session = session;
        _engine = engine;

        _session.Changed += OnSessionChanged;
        ApplyConfig(_session.Current);
        Refresh();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SyncOffsetSlider.ValueChanged -= OnSyncOffsetChanged;

        if (_session is not null)
        {
            _session.Changed -= OnSessionChanged;
            _session = null;
        }

        _engine = null;
    }

    /// <summary>Re-reads the current song, status and source id from the engine.</summary>
    internal void Refresh()
    {
        if (_disposed || _engine is null)
        {
            return;
        }

        var sample = _engine.CurrentSample;

        TitleText.Text = DiagnosticsText.SongTitle(sample);
        ArtistText.Text = DiagnosticsText.SongArtist(sample);
        RenderStatus(_engine.Status);

        var sourceId = sample is { } current && !string.IsNullOrWhiteSpace(current.SourceId)
            ? current.SourceId
            : SourceIdPlaceholder;

        // Only touch the text box when the id actually changes so an open
        // selection is not cleared by the once-per-second refresh.
        if (!string.Equals(SourceIdBox.Text, sourceId, StringComparison.Ordinal))
        {
            SourceIdBox.Text = sourceId;
        }

        RenderDiagnostics(sample);
    }

    /// <summary>
    /// Renders the four playback-diagnostics rows from the read-only sample
    /// snapshot: clock source, raw timeline, memory read state and CanSeek.
    /// </summary>
    internal void RenderDiagnostics(PlaybackSample? sample)
    {
        var enabled = _session?.Current.System.NeteaseMemoryClock ?? false;
        var diagnostics = sample?.MemoryDiagnostics
            ?? new MemoryClockDiagnostics(enabled, null, null);

        ClockSourceText.Text = DiagnosticsText.ClockSourceLabel(
            sample?.Source ?? ClockSource.NoProgress);
        TimelineText.Text = DiagnosticsText.TimelineLine(
            sample?.SmtcPosition ?? TimeSpan.Zero,
            sample?.SmtcDuration ?? TimeSpan.Zero,
            sample?.SmtcLastUpdated);
        MemoryReadText.Text = DiagnosticsText.MemoryReadLabel(diagnostics);
        CanSeekText.Text = DiagnosticsText.CanSeekValue;
    }

    /// <summary>
    /// Renders the match status and shows the loading indicator while the engine
    /// is matching (design doc section 7 item 57). Driven purely from the status
    /// string so the engine stays untouched.
    /// </summary>
    internal void RenderStatus(string status)
    {
        StatusText.Text = status;

        var matching = DiagnosticsText.IsMatching(status);
        StatusLoading.IsRunning = matching;
        StatusLoading.Visibility = matching ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Shows or hides the SMTC guidance banner.</summary>
    internal void SetGuideVisible(bool visible) =>
        SmtcGuideBanner.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

    private void OnSessionChanged(AppConfig config) => ApplyConfig(config);

    private void ApplyConfig(AppConfig config)
    {
        if (_disposed)
        {
            return;
        }

        _syncing = true;
        try
        {
            SyncOffsetSlider.Value = Math.Clamp(config.Lyrics.SyncOffsetSeconds, -5, 5);
        }
        finally
        {
            _syncing = false;
        }
    }

    private void OnSyncOffsetChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_syncing || _disposed || _session is null)
        {
            return;
        }

        var offset = Math.Round(SyncOffsetSlider.Value, 1);
        _session.Update(config => config.Lyrics.SyncOffsetSeconds = offset);
    }

    private void OnRematchClick(object sender, RoutedEventArgs e)
    {
        if (_disposed || _engine is null || _session is null)
        {
            return;
        }

        if (_engine.CurrentSample is null)
        {
            _session.Notify("当前没有正在播放的歌曲，无法重新匹配", isError: true);
            return;
        }

        _engine.RematchCurrentSong();
        _session.Notify("正在重新匹配当前歌曲");
    }

    private void OnDismissGuideClick(object sender, RoutedEventArgs e)
    {
        SetGuideVisible(false);
        GuideDismissed?.Invoke(this, EventArgs.Empty);
    }

    private void OnResetClick(object sender, RoutedEventArgs e) =>
        ResetRequested?.Invoke(this, EventArgs.Empty);
}
