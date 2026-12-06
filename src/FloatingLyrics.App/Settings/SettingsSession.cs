using System.Windows.Threading;
using FloatingLyrics.App.Configuration;
using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Settings;

/// <summary>State of the debounced auto-save, shown in the settings footer.</summary>
internal enum SaveStatus
{
    Idle,
    Saving,
    Saved,
    Failed,
}

/// <summary>
/// The single entry point the settings UI uses to read and write configuration.
/// Writes go through <see cref="ConfigService"/> (300 ms debounce) and are
/// reported as <see cref="SaveStatus"/>; changes that arrive from outside
/// (config.json edited by hand) only refresh the UI and are never written back,
/// which would otherwise bounce the file between the app and the editor.
/// </summary>
internal sealed class SettingsSession : IDisposable
{
    private static readonly TimeSpan SaveStatusDelay = TimeSpan.FromMilliseconds(300);

    private readonly ConfigService _config;
    private readonly DispatcherTimer _saveStatusTimer;
    private bool _disposed;

    public SettingsSession(ConfigService config)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));

        // The session belongs to the thread that creates it (the settings window's
        // UI thread), so its status timer runs on that thread's dispatcher instead
        // of whichever dispatcher the process-wide Application happens to own.
        _saveStatusTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher.CurrentDispatcher)
        {
            Interval = SaveStatusDelay,
        };
        _saveStatusTimer.Tick += OnSaveStatusTimerTick;

        _config.Changed += OnConfigChanged;
        _config.SaveFailed += OnSaveFailed;
    }

    /// <summary>Live configuration; the instance is replaced on an external reload.</summary>
    public AppConfig Current => _config.Current;

    public SaveStatus SaveStatus { get; private set; } = SaveStatus.Idle;

    /// <summary>
    /// True when the most recent failure was an <see cref="UnauthorizedAccessException"/>,
    /// so the footer can explain the cause instead of only saying the save failed.
    /// </summary>
    public bool SaveFailedDueToPermission { get; private set; }

    /// <summary>Raised after every write and after an external reload.</summary>
    public event Action<AppConfig>? Changed;

    public event Action<SaveStatus>? SaveStatusChanged;

    /// <summary>Raised for the short-lived footer notifications (message, isError).</summary>
    public event Action<string, bool>? Notified;

    public void Update(Action<AppConfig> mutate)
    {
        ArgumentNullException.ThrowIfNull(mutate);

        if (_disposed)
        {
            // Controls can still fire change handlers while the window tears down.
            return;
        }

        // Saving has to be visible to the Changed subscribers of this very write:
        // ConfigService raises Changed synchronously on this dispatcher.
        _saveStatusTimer.Stop();
        SetSaveStatus(SaveStatus.Saving);

        _config.Update(mutate);

        // The write is debounced inside ConfigService, so it is only pending here.
        _saveStatusTimer.Start();
    }

    public void ResetScope(SettingsScope scope) => Update(config => SettingsScopes.Reset(scope, config));

    public void Notify(string message, bool isError = false)
    {
        if (_disposed)
        {
            return;
        }

        Notified?.Invoke(message, isError);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _config.Changed -= OnConfigChanged;
        _config.SaveFailed -= OnSaveFailed;
        _saveStatusTimer.Stop();
        _saveStatusTimer.Tick -= OnSaveStatusTimerTick;
    }

    private void OnConfigChanged(AppConfig config)
    {
        if (_disposed)
        {
            return;
        }

        // Refresh only: writing the external value back would fight the editor.
        Changed?.Invoke(config);
    }

    internal void OnSaveFailed(Exception ex)
    {
        if (_disposed)
        {
            return;
        }

        var permissionFailure = ex is UnauthorizedAccessException;

        // ConfigService.SaveNow() is public and can be called from any thread, so
        // hop onto the session's dispatcher before touching the timer and status.
        var dispatcher = _saveStatusTimer.Dispatcher;
        if (dispatcher.CheckAccess())
        {
            SaveFailedDueToPermission = permissionFailure;
            MarkSaveFailed();
            return;
        }

        dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            SaveFailedDueToPermission = permissionFailure;
            MarkSaveFailed();
        }));
    }

    private void MarkSaveFailed()
    {
        if (_disposed)
        {
            return;
        }

        // Stay Failed until a later write succeeds; drop the pending "Saved" tick.
        _saveStatusTimer.Stop();
        SetSaveStatus(SaveStatus.Failed);
    }

    private void OnSaveStatusTimerTick(object? sender, EventArgs e)
    {
        _saveStatusTimer.Stop();

        if (_disposed || SaveStatus != SaveStatus.Saving)
        {
            return;
        }

        SetSaveStatus(SaveStatus.Saved);
    }

    private void SetSaveStatus(SaveStatus status)
    {
        if (status != SaveStatus.Failed)
        {
            // The reason only applies to the failure it described.
            SaveFailedDueToPermission = false;
        }

        if (SaveStatus == status)
        {
            return;
        }

        SaveStatus = status;
        SaveStatusChanged?.Invoke(status);
    }
}
