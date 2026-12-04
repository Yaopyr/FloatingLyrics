using System.IO;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Playback;
using FloatingLyrics.App.UI;
using FloatingLyrics.Core.Playback;
using FloatingLyrics.Core.Windows;

namespace FloatingLyrics.App.Taskbar;

/// <summary>
/// Snapshot handed to <see cref="TaskbarWidgetWindow.Apply"/>.
/// </summary>
public sealed record TaskbarWidgetState(
    string Title,
    string Artist,
    TimeSpan Position,
    TimeSpan Duration,
    bool IsPlaying,
    bool CanSkipPrevious,
    bool CanTogglePlayPause,
    bool CanSkipNext,
    ImageSource? Cover);

/// <summary>
/// Keeps the now-playing pill glued to the taskbar notification area. A single
/// 250 ms dispatcher timer locates the taskbar (re-finding it after an explorer
/// restart), computes the physical rectangle, reasserts topmost and refreshes
/// the interpolated progress. Playback samples arrive on a background thread
/// and are marshalled to the UI thread before touching any WPF state.
/// </summary>
/// <remarks>
/// The controller owns the <see cref="IPlaybackWatcher"/> it is given: it must
/// be a widget-dedicated, NetEase-only watcher (never the configurable lyrics
/// watcher). <see cref="Start"/> subscribes and starts polling, and
/// <see cref="Dispose"/> stops and disposes it with a synchronous wait.
/// </remarks>
public sealed class TaskbarWidgetController : IDisposable
{
    private const double WidgetWidthDip = 84;
    private const double MinWidgetHeightDip = 26;
    private const double TaskbarVerticalPaddingDip = 22;
    private const double MinVisibleRatio = 0.6;
    private const double AutoHideVisibleRatio = 0.98;
    private const int CoverCacheCapacity = 8;

    private readonly IPlaybackWatcher _watcher;
    private readonly IPlaybackController _playback;
    private readonly AppMenu _menu;
    private readonly Action<string?> _openNetease;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _topmostTimer;
    private readonly PlaybackClock _clock = new();
    private readonly Dictionary<string, ImageSource?> _coverCache = new(StringComparer.Ordinal);
    private readonly Queue<string> _coverOrder = new();
    private readonly HashSet<string> _loggedControlFailures = new(StringComparer.Ordinal);

    private TaskbarWidgetWindow? _window;
    private AcrylicMenuWindow? _menuWindow;
    private PlaybackSample? _sample;
    private string? _trackKey;
    private double _appliedHeightDip = -1;
    private bool _enabled;
    private bool _fullscreenHidden;
    private bool _autoHidden;
    private bool _started;
    private bool _disposed;

    public TaskbarWidgetController(
        IPlaybackWatcher watcher,
        IPlaybackController playback,
        AppMenu menu,
        Action<string?> openNetease)
    {
        _watcher = watcher ?? throw new ArgumentNullException(nameof(watcher));
        _playback = playback ?? throw new ArgumentNullException(nameof(playback));
        _menu = menu ?? throw new ArgumentNullException(nameof(menu));
        _openNetease = openNetease ?? throw new ArgumentNullException(nameof(openNetease));
        _dispatcher = System.Windows.Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;

        _timer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(250),
        };
        _timer.Tick += OnTimerTick;

        _topmostTimer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(16),
        };
        _topmostTimer.Tick += OnTopmostTick;
    }

    public void Start()
    {
        if (!_dispatcher.CheckAccess())
        {
            Post(Start);
            return;
        }

        if (_disposed || _started)
        {
            return;
        }

        _started = true;
        _watcher.SampleReceived += OnSampleReceived;
        _timer.Start();
        _topmostTimer.Start();
        _ = StartWatcherAsync();
        RefreshPosition();
    }

    public void SetEnabled(bool enabled)
    {
        if (!_dispatcher.CheckAccess())
        {
            Post(() => SetEnabled(enabled));
            return;
        }

        if (_disposed || _enabled == enabled)
        {
            return;
        }

        _enabled = enabled;
        RefreshPosition();
    }

    public void SetFullscreenHidden(bool hidden)
    {
        if (!_dispatcher.CheckAccess())
        {
            Post(() => SetFullscreenHidden(hidden));
            return;
        }

        if (_disposed || _fullscreenHidden == hidden)
        {
            return;
        }

        _fullscreenHidden = hidden;
        RefreshPosition();
    }

    /// <summary>
    /// Re-locates the taskbar, applies hide conditions, positions the pill and
    /// refreshes the displayed state. Marshals to the UI thread when needed.
    /// </summary>
    public void RefreshPosition()
    {
        if (!_dispatcher.CheckAccess())
        {
            Post(RefreshPosition);
            return;
        }

        if (_disposed)
        {
            return;
        }

        if (!_enabled || _fullscreenHidden)
        {
            _autoHidden = false;
            Hide();
            return;
        }

        if (!TaskbarLocator.TryGet(out var snapshot)
            || !TaskbarLayout.IsHorizontal(snapshot.Taskbar))
        {
            _autoHidden = false;
            Hide();
            return;
        }

        var visibleRatio = TaskbarLayout.VisibleRatio(snapshot.Taskbar, snapshot.Screen);
        if (visibleRatio < MinVisibleRatio)
        {
            _autoHidden = false;
            Hide();
            return;
        }

        // Auto-hide starts moving the taskbar down before it is fully gone.
        // Fade in place and stop following it so the widget never slides away.
        if (visibleRatio < AutoHideVisibleRatio)
        {
            if (!_autoHidden)
            {
                _autoHidden = true;
                _window?.FadeOut();
            }

            return;
        }

        var wasAutoHidden = _autoHidden;
        _autoHidden = false;

        var heightDip = Math.Max(
            MinWidgetHeightDip,
            snapshot.Taskbar.Height / snapshot.DpiScale - TaskbarVerticalPaddingDip);
        var rect = TaskbarLayout.PlaceWidget(
            snapshot.Taskbar,
            snapshot.TrayNotify,
            WidgetWidthDip,
            heightDip,
            snapshot.DpiScale);
        if (rect is null)
        {
            Hide();
            return;
        }

        EnsureWindow(heightDip);
        _window!.PlaceAt(rect.Value);
        _window.Apply(BuildState());
        if (wasAutoHidden)
        {
            _window.FadeIn();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Stop();
        _timer.Tick -= OnTimerTick;
        _topmostTimer.Stop();
        _topmostTimer.Tick -= OnTopmostTick;

        if (_started)
        {
            _watcher.SampleReceived -= OnSampleReceived;
            _started = false;

            try
            {
                // The widget watcher's poll loop uses ConfigureAwait(false) and
                // marshals samples through BeginInvoke, so this bounded wait
                // cannot deadlock the UI thread.
                _watcher.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                AppLog.Error("Taskbar widget playback watcher failed to stop.", ex);
            }
        }

        _menuWindow?.Close();
        _menuWindow = null;

        _window?.Close();
        _window = null;
    }

    private async Task StartWatcherAsync()
    {
        try
        {
            await _watcher.StartAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            AppLog.Error("Taskbar widget playback watcher failed to start.", ex);
        }
    }

    private void OnTimerTick(object? sender, EventArgs e) => RefreshPosition();

    private void OnTopmostTick(object? sender, EventArgs e)
    {
        if (_disposed || !_enabled || _fullscreenHidden || _autoHidden)
        {
            return;
        }

        _window?.BringToTop();
    }

    private void Post(Action action)
    {
        if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
        {
            return;
        }

        _dispatcher.BeginInvoke(DispatcherPriority.Background, action);
    }

    private void OnSampleReceived(PlaybackSample? sample)
    {
        if (_disposed || _dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
        {
            return;
        }

        _dispatcher.BeginInvoke(DispatcherPriority.Background, () => HandleSample(sample));
    }

    private void HandleSample(PlaybackSample? sample)
    {
        if (_disposed)
        {
            return;
        }

        if (sample is null)
        {
            _sample = null;
            _trackKey = null;
            _clock.Reset();
            _window?.Apply(null);
            return;
        }

        var key = BuildTrackKey(sample);
        if (!string.Equals(key, _trackKey, StringComparison.Ordinal))
        {
            _trackKey = key;
            _clock.TrackSong(sample.Duration);
        }

        _clock.Update(
            new PlaybackSnapshot(sample.Position, sample.Duration, sample.IsPlaying, sample.SampledAt),
            sample.SampledAt);
        _sample = sample;
        _window?.Apply(BuildState());
    }

    private TaskbarWidgetState? BuildState()
    {
        var sample = _sample;
        if (sample is null)
        {
            return null;
        }

        var capabilities = sample.Capabilities;
        return new TaskbarWidgetState(
            sample.Title,
            sample.Artist,
            _clock.GetPosition(DateTimeOffset.Now),
            sample.Duration,
            sample.IsPlaying,
            capabilities.CanSkipPrevious,
            capabilities.CanTogglePlayPause,
            capabilities.CanSkipNext,
            ResolveCover(sample));
    }

    private static string BuildTrackKey(PlaybackSample sample) =>
        $"{sample.Title}|{sample.Artist}|{sample.Duration}|{sample.SourceId}";

    private ImageSource? ResolveCover(PlaybackSample sample)
    {
        var key = _trackKey ?? string.Empty;
        if (_coverCache.TryGetValue(key, out var cached) && cached is not null)
        {
            return cached;
        }

        if (sample.CoverBytes is not { Length: > 0 } bytes)
        {
            StoreCover(key, null);
            return null;
        }

        var image = TryDecodeCover(bytes);
        StoreCover(key, image);
        return image;
    }

    private static ImageSource? TryDecodeCover(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Taskbar widget cover decode failed: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    private void StoreCover(string key, ImageSource? image)
    {
        if (_coverCache.ContainsKey(key))
        {
            _coverCache[key] = image;
            return;
        }

        _coverCache[key] = image;
        _coverOrder.Enqueue(key);
        while (_coverOrder.Count > CoverCacheCapacity)
        {
            _coverCache.Remove(_coverOrder.Dequeue());
        }
    }

    private void EnsureWindow(double heightDip)
    {
        if (_window is null)
        {
            _window = new TaskbarWidgetWindow();
            _window.CoverActivated += (_, _) => OpenNetease();
            _window.PreviousRequested += (_, _) => RunControl("previous", _playback.TrySkipPreviousAsync);
            _window.PlayPauseRequested += (_, _) => RunControl("play/pause", _playback.TryTogglePlayPauseAsync);
            _window.NextRequested += (_, _) => RunControl("next", _playback.TrySkipNextAsync);
            _window.MenuRequested += (_, _) => ShowMenu();
            AppLog.Info("Taskbar widget window created.");
        }

        if (Math.Abs(heightDip - _appliedHeightDip) > 0.01)
        {
            _appliedHeightDip = heightDip;
            _window.Width = WidgetWidthDip;
            _window.Height = heightDip;
        }

        if (!_window.IsVisible)
        {
            // Show off-screen first; the very same tick places the real
            // rectangle through SetWindowPos, so no stray frame flashes.
            _window.ResetFade();
            _window.Left = -20000;
            _window.Top = -20000;
            _window.Show();
        }
    }

    private void Hide()
    {
        if (_window is { IsVisible: true })
        {
            _window.ResetFade();
            _window.Hide();
        }
    }

    private async void RunControl(string name, Func<CancellationToken, Task<bool>> operation)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            var succeeded = await operation(CancellationToken.None);
            if (!succeeded)
            {
                LogControlFailureOnce(name, "the session rejected the request");
            }
        }
        catch (Exception ex)
        {
            LogControlFailureOnce(name, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    private void LogControlFailureOnce(string name, string detail)
    {
        if (!_loggedControlFailures.Add(name))
        {
            return;
        }

        AppLog.Warn($"Taskbar widget {name} command failed: {detail}");
    }

    private void OpenNetease()
    {
        if (_disposed)
        {
            return;
        }

        AppLog.Info("NetEase client open requested from the taskbar widget.");
        _openNetease(_sample?.SourceId);
    }

    private void ShowMenu()
    {
        if (_disposed)
        {
            return;
        }

        _menuWindow?.Close();

        var window = new AcrylicMenuWindow(_menu.Build());
        _menuWindow = window;
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_menuWindow, window))
            {
                _menuWindow = null;
            }
        };

        var handle = new WindowInteropHelper(window).EnsureHandle();
        if (handle != IntPtr.Zero)
        {
            NativeMethods.SetForegroundWindow(handle);
        }

        if (!NativeMethods.GetCursorPos(out var cursor))
        {
            return;
        }

        var scale = GetScaleForPoint(cursor);
        window.ShowAt(cursor.X / scale, cursor.Y / scale);
    }

    private static double GetScaleForPoint(NativePoint point)
    {
        var monitor = NativeMethods.MonitorFromPoint(
            point,
            NativeMethods.MonitorDefaultToNearest);
        if (monitor != IntPtr.Zero
            && NativeMethods.GetDpiForMonitor(monitor, 0, out var dpiX, out _) == 0
            && dpiX > 0)
        {
            return dpiX / 96.0;
        }

        return 1.0;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    private static class NativeMethods
    {
        internal const int MonitorDefaultToNearest = 2;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        internal static extern IntPtr MonitorFromPoint(NativePoint point, int flags);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        internal static extern bool GetCursorPos(out NativePoint point);

        [System.Runtime.InteropServices.DllImport("Shcore.dll")]
        internal static extern int GetDpiForMonitor(
            IntPtr monitor,
            int dpiType,
            out uint dpiX,
            out uint dpiY);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        internal static extern bool SetForegroundWindow(IntPtr hwnd);
    }
}
