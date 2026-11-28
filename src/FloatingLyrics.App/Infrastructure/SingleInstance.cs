namespace FloatingLyrics.App.Infrastructure;

/// <summary>
/// Named mutex based single-instance guard. A second process signals the
/// running instance through a named event and exits; the first instance listens
/// on a background thread and raises <see cref="SecondInstanceStarted"/>.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private const string SignalSuffix = ".signal";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _signal;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly Thread? _listener;
    private bool _disposed;

    public SingleInstance(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("A single-instance name is required.", nameof(name));
        }

        // The event is created by both roles first so a second process can
        // always signal even if it wins the race against the first one.
        _signal = new EventWaitHandle(false, EventResetMode.AutoReset, name + SignalSuffix);
        _mutex = new Mutex(initiallyOwned: true, name, out var createdNew);
        IsFirstInstance = createdNew;

        if (IsFirstInstance)
        {
            _listener = new Thread(Listen)
            {
                IsBackground = true,
                Name = $"{name} listener",
            };
            _listener.Start();
        }
        else
        {
            try
            {
                _signal.Set();
            }
            catch (Exception ex) when (ex is ObjectDisposedException or UnauthorizedAccessException)
            {
                AppLog.Warn($"Second instance could not signal the running instance: {ex.Message}");
            }
        }
    }

    public bool IsFirstInstance { get; }

    public event Action? SecondInstanceStarted;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cancellation.Cancel();

        if (_listener is not null)
        {
            try
            {
                _listener.Join(TimeSpan.FromSeconds(1));
            }
            catch (ThreadStateException)
            {
                // The listener was never started or has already stopped.
            }
        }

        _signal.Dispose();
        _cancellation.Dispose();

        if (IsFirstInstance)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // The mutex was not owned by this thread anymore.
            }
        }

        _mutex.Dispose();
    }

    private void Listen()
    {
        var handles = new[] { _signal, _cancellation.Token.WaitHandle };
        while (!_cancellation.IsCancellationRequested)
        {
            int index;
            try
            {
                index = WaitHandle.WaitAny(handles);
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            if (index != 0)
            {
                return;
            }

            AppLog.Info("Second instance signaled the running instance.");
            try
            {
                SecondInstanceStarted?.Invoke();
            }
            catch (Exception ex)
            {
                AppLog.Error("Second instance handler failed.", ex);
            }
        }
    }
}
