using System.IO;
using System.Windows.Threading;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Configuration;

public sealed class ConfigService : IDisposable
{
    private static readonly TimeSpan SaveDebounce = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan ReloadDebounce = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan SelfSaveSuppression = TimeSpan.FromSeconds(1);

    private readonly ConfigStore _store;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _saveTimer;
    private readonly DispatcherTimer _reloadTimer;
    private readonly FileSystemWatcher? _watcher;
    private long _suppressWatcherUntilTicks;
    private string _lastConfigJson;
    private bool _usingFallbackDefaults;
    private bool _disposed;

    /// <param name="store">Configuration file to load and save.</param>
    /// <param name="dispatcher">
    /// Dispatcher that owns the debounce timers and raises <see cref="Changed"/>.
    /// Defaults to the application's dispatcher; tests pass the current thread's
    /// dispatcher so they can drive the timers without a process-wide Application.
    /// </param>
    public ConfigService(ConfigStore store, Dispatcher? dispatcher = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _dispatcher = dispatcher ?? System.Windows.Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        Current = LoadOrDefault(out _usingFallbackDefaults);
        _lastConfigJson = ConfigStore.Serialize(Current);

        _saveTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = SaveDebounce };
        _saveTimer.Tick += OnSaveTimerTick;

        _reloadTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = ReloadDebounce };
        _reloadTimer.Tick += OnReloadTimerTick;

        _watcher = CreateWatcher();
    }

    public AppConfig Current { get; private set; }

    public event Action<AppConfig>? Changed;

    /// <summary>
    /// Raised when writing the configuration file failed. Subscribers must not
    /// throw: an exception here would replace the original I/O error and escape
    /// <see cref="SaveNow"/> or <see cref="Dispose"/>.
    /// </summary>
    public event Action<Exception>? SaveFailed;

    public void Update(Action<AppConfig> mutate)
    {
        ArgumentNullException.ThrowIfNull(mutate);

        mutate(Current);
        Current.Normalize();
        _lastConfigJson = ConfigStore.Serialize(Current);
        ScheduleSave();
        RaiseChanged();
    }

    public void ReloadFromDisk()
    {
        _saveTimer.Stop();

        try
        {
            var loaded = _store.Load();
            var json = ConfigStore.Serialize(loaded);
            if (string.Equals(json, _lastConfigJson, StringComparison.Ordinal))
            {
                // The file was touched (sync client, editor, delayed watcher
                // event) but no setting changed; rebuilding the overlay here
                // would re-randomize the 3D pose and make the line jump.
                return;
            }

            Current = loaded;
            _lastConfigJson = json;
            _usingFallbackDefaults = false;
            AppLog.Info("Configuration changed on disk; refreshing overlay.");
            RaiseChanged();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Keep the last known-good configuration when the file is locked
            // or access is denied.
            AppLog.Error("Configuration reload failed; keeping current settings.", ex);
        }
    }

    public void SaveNow()
    {
        _saveTimer.Stop();
        _reloadTimer.Stop();
        Volatile.Write(ref _suppressWatcherUntilTicks, DateTime.UtcNow.Add(SelfSaveSuppression).Ticks);

        if (!CanOverwriteConfigurationFile())
        {
            return;
        }

        try
        {
            _store.Save(Current);
            _lastConfigJson = ConfigStore.Serialize(Current);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Saving is best effort; the next change tries again.
            AppLog.Error("Configuration save failed.", ex);
            SaveFailed?.Invoke(ex);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var hadPendingSave = _saveTimer.IsEnabled;
        _saveTimer.Stop();
        _reloadTimer.Stop();

        if (hadPendingSave && CanOverwriteConfigurationFile())
        {
            try
            {
                _store.Save(Current);
                _lastConfigJson = ConfigStore.Serialize(Current);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Error("Configuration save failed during shutdown.", ex);
                SaveFailed?.Invoke(ex);
            }
        }

        _saveTimer.Tick -= OnSaveTimerTick;
        _reloadTimer.Tick -= OnReloadTimerTick;

        if (_watcher is not null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Changed -= OnWatchedFileChanged;
            _watcher.Created -= OnWatchedFileChanged;
            _watcher.Renamed -= OnWatchedFileRenamed;
            _watcher.Dispose();
        }
    }

    private void ScheduleSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private AppConfig LoadOrDefault(out bool usedFallback)
    {
        try
        {
            usedFallback = false;
            return _store.Load();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Configuration load failed; using defaults.", ex);
            usedFallback = true;
            return AppConfig.CreateDefault();
        }
    }

    /// <summary>
    /// Guards against overwriting a valid-but-temporarily-unreadable config with
    /// the fallback defaults. While the startup load is still unresolved, probe
    /// the file again; if it is readable, the current in-memory config (which
    /// includes the user's pending change) may be saved, otherwise the write is
    /// skipped and logged.
    /// </summary>
    private bool CanOverwriteConfigurationFile()
    {
        if (!_usingFallbackDefaults)
        {
            return true;
        }

        try
        {
            // Probe only; the in-memory config already holds pending edits.
            _ = _store.Load();
            _usingFallbackDefaults = false;
            AppLog.Info("Configuration file is readable again; saving current settings.");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn(
                $"Configuration save skipped: the startup load failed and the file is still unreadable ({ex.GetType().Name}: {ex.Message}).");
            return false;
        }
    }

    private void RaiseChanged()
    {
        Dispatch(() =>
        {
            if (!_disposed)
            {
                Changed?.Invoke(Current);
            }
        });
    }

    private FileSystemWatcher? CreateWatcher()
    {
        try
        {
            var fullPath = Path.GetFullPath(_store.Path);
            var directory = Path.GetDirectoryName(fullPath);
            var fileName = Path.GetFileName(fullPath);
            if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(fileName))
            {
                return null;
            }

            Directory.CreateDirectory(directory);
            var watcher = new FileSystemWatcher(directory, fileName)
            {
                NotifyFilter = NotifyFilters.FileName
                    | NotifyFilters.LastWrite
                    | NotifyFilters.Size
                    | NotifyFilters.CreationTime,
            };
            watcher.Changed += OnWatchedFileChanged;
            watcher.Created += OnWatchedFileChanged;
            watcher.Renamed += OnWatchedFileRenamed;
            watcher.EnableRaisingEvents = true;
            return watcher;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private void OnWatchedFileChanged(object sender, FileSystemEventArgs e) => ScheduleReloadFromWatcher();

    private void OnWatchedFileRenamed(object sender, RenamedEventArgs e) => ScheduleReloadFromWatcher();

    private void ScheduleReloadFromWatcher()
    {
        if (_disposed || IsWatcherSuppressed())
        {
            return;
        }

        Dispatch(() =>
        {
            if (_disposed || IsWatcherSuppressed())
            {
                return;
            }

            _reloadTimer.Stop();
            _reloadTimer.Start();
        });
    }

    private void OnSaveTimerTick(object? sender, EventArgs e)
    {
        _saveTimer.Stop();
        if (_disposed)
        {
            return;
        }

        SaveNow();
    }

    private void OnReloadTimerTick(object? sender, EventArgs e)
    {
        _reloadTimer.Stop();
        if (_disposed || IsWatcherSuppressed())
        {
            return;
        }

        ReloadFromDisk();
    }

    private bool IsWatcherSuppressed() =>
        DateTime.UtcNow.Ticks < Volatile.Read(ref _suppressWatcherUntilTicks);

    private void Dispatch(Action action)
    {
        if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
        {
            return;
        }

        if (_dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            _dispatcher.BeginInvoke(DispatcherPriority.Background, action);
        }
    }
}
