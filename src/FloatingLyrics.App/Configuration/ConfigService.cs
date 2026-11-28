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
    private bool _disposed;

    public ConfigService(ConfigStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _dispatcher = System.Windows.Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        Current = LoadOrDefault();

        _saveTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = SaveDebounce };
        _saveTimer.Tick += OnSaveTimerTick;

        _reloadTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = ReloadDebounce };
        _reloadTimer.Tick += OnReloadTimerTick;

        _watcher = CreateWatcher();
    }

    public AppConfig Current { get; private set; }

    public event Action<AppConfig>? Changed;

    public void Update(Action<AppConfig> mutate)
    {
        ArgumentNullException.ThrowIfNull(mutate);

        mutate(Current);
        Current.Normalize();
        ScheduleSave();
        RaiseChanged();
    }

    public void ReloadFromDisk()
    {
        _saveTimer.Stop();

        try
        {
            Current = _store.Load();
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

        try
        {
            _store.Save(Current);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Saving is best effort; the next change tries again.
            AppLog.Error("Configuration save failed.", ex);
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

        if (hadPendingSave)
        {
            try
            {
                _store.Save(Current);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Error("Configuration save failed during shutdown.", ex);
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

    private AppConfig LoadOrDefault()
    {
        try
        {
            return _store.Load();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Configuration load failed; using defaults.", ex);
            return AppConfig.CreateDefault();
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
