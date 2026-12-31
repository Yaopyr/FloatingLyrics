using FloatingLyrics.Core.Netease.MemoryClock;

namespace FloatingLyrics.App.Infrastructure.NeteaseMemory;

/// <summary>
/// Drives the independent NetEase memory-clock sampling loop (ADR-0003):
/// 233 ms while playing, 1.5 s while paused, 2 s while idle, with the 5 s /
/// 15 s / 60 s backoff ladder on read failures. The loop only attaches to the
/// cloudmusic process while the switch is on and an SMTC session identifies
/// NetEase; otherwise the handle is released and the loop parks until woken.
/// </summary>
internal sealed class NeteaseMemorySampler : IDisposable
{
    private static readonly TimeSpan IdleRetryDelay = TimeSpan.FromSeconds(1);

    private readonly object _gate = new();
    private readonly ManualResetEventSlim _wake = new(false);

    private NeteaseMemorySession? _session;
    private CancellationTokenSource? _cancellation;
    private Task? _loop;
    private bool _enabled;
    private bool _sessionActive;
    private bool _disposed;

    public NeteaseMemorySampler(bool enabled)
    {
        _enabled = enabled;
    }

    /// <summary>Raised on every readable memory snapshot; carries no SMTC metadata.</summary>
    public event Action? SnapshotHit;

    /// <summary>The latest readable snapshot, or null when none is attached.</summary>
    public MemoryClockSnapshot? Latest { get; private set; }

    /// <summary>Enables or disables the memory clock; disabling releases the process handle at once.</summary>
    public void SetEnabled(bool enabled)
    {
        lock (_gate)
        {
            if (_enabled == enabled || _disposed)
            {
                return;
            }

            _enabled = enabled;
            if (!enabled)
            {
                ReleaseAttachmentLocked();
            }
        }

        Wake();
        EnsureLoopLocked();
    }

    /// <summary>Marks whether an SMTC session identifies NetEase; without it the sampler detaches and parks.</summary>
    public void SetSessionActive(bool active)
    {
        lock (_gate)
        {
            if (_sessionActive == active || _disposed)
            {
                return;
            }

            _sessionActive = active;
            if (!active)
            {
                ReleaseAttachmentLocked();
            }
        }

        Wake();
        EnsureLoopLocked();
    }

    private bool ShouldRunLocked() => _enabled && _sessionActive && !_disposed;

    private void EnsureLoopLocked()
    {
        lock (_gate)
        {
            if (_disposed || !ShouldRunLocked() || _loop is not null)
            {
                return;
            }

            _cancellation = new CancellationTokenSource();
            var token = _cancellation.Token;
            _loop = Task.Run(() => LoopAsync(token), CancellationToken.None);
        }
    }

    private async Task LoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            if (!ShouldRun())
            {
                lock (_gate)
                {
                    ReleaseAttachmentLocked();
                }

                try
                {
                    _wake.Wait(cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                _wake.Reset();
                continue;
            }

            NeteaseMemoryReadResult result;
            NeteaseMemorySession? session;
            lock (_gate)
            {
                _session ??= new NeteaseMemorySession();
                session = _session;
                result = session.ReadOnce();
            }

            var delay = result.Status switch
            {
                NeteaseMemoryStatus.Hit => session.CurrentCadence,
                NeteaseMemoryStatus.ScanFailed => session.BackoffDelay,
                _ => IdleRetryDelay,
            };

            if (result.Status == NeteaseMemoryStatus.Hit && result.Snapshot is { } snapshot)
            {
                Latest = snapshot;
                SnapshotHit?.Invoke();
            }
            else if (result.Status is NeteaseMemoryStatus.ProcessNotFound
                or NeteaseMemoryStatus.ThirtyTwoBit
                or NeteaseMemoryStatus.AttachFailed)
            {
                // The target process is unavailable or unreadable: drop the
                // handle at once instead of holding it until the next gate update.
                lock (_gate)
                {
                    ReleaseAttachmentLocked();
                }
            }

            try
            {
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private bool ShouldRun()
    {
        lock (_gate)
        {
            return ShouldRunLocked();
        }
    }

    private void ReleaseAttachmentLocked()
    {
        _session?.Dispose();
        _session = null;
        Latest = null;
    }

    private void Wake() => _wake.Set();

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _cancellation?.Cancel();
            ReleaseAttachmentLocked();
        }

        _wake.Set();
        try
        {
            _loop?.Wait();
        }
        catch (AggregateException)
        {
            // Cancellation is the normal shutdown path.
        }

        _cancellation?.Dispose();
        _wake.Dispose();
    }
}
