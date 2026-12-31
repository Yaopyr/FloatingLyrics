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
    private static readonly TimeSpan ThirtyTwoBitParkDelay = TimeSpan.FromSeconds(2);

    private readonly object _gate = new();
    private readonly ManualResetEventSlim _wake = new(false);

    private NeteaseMemorySession? _session;
    private CancellationTokenSource? _cancellation;
    private Task? _loop;
    private bool _enabled;
    private bool _sessionActive;
    private bool _disposed;

    // Latest snapshot crosses from the sampler loop to the hub poll loop; the
    // volatile backing field guarantees publication without taking the gate.
    private volatile MemoryClockSnapshot? _latest;

    // Read-state diagnostics, read back by the hub for the flyout snapshot.
    private NeteaseMemoryStatus? _lastStatus;
    private TimeSpan? _lastBackoffDelay;
    private bool _lastHit;
    private int? _lastFailureTier;
    private bool _thirtyTwoBitNotified;

    public NeteaseMemorySampler(bool enabled)
    {
        _enabled = enabled;
    }

    /// <summary>Raised on the first 32-bit client detection in this run; carries no SMTC metadata.</summary>
    public event Action? ThirtyTwoBitDetected;

    /// <summary>Raised on every readable memory snapshot; carries no SMTC metadata.</summary>
    public event Action? SnapshotHit;

    /// <summary>The latest readable snapshot, or null when none is attached.</summary>
    public MemoryClockSnapshot? Latest => _latest;

    /// <summary>Read-only snapshot of the sampler condition for the diagnostics flyout.</summary>
    public MemoryClockDiagnostics Diagnostics
    {
        get
        {
            lock (_gate)
            {
                return new MemoryClockDiagnostics(_enabled, _lastStatus, _lastBackoffDelay);
            }
        }
    }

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
                NeteaseMemoryStatus.AttachFailed => session.BackoffDelay,
                NeteaseMemoryStatus.ThirtyTwoBit => ThirtyTwoBitParkDelay,
                _ => IdleRetryDelay,
            };

            RecordRead(result.Status, session, result.Detail);

            if (result.Status == NeteaseMemoryStatus.Hit && result.Snapshot is { } snapshot)
            {
                _latest = snapshot;
                SnapshotHit?.Invoke();
            }
            else if (result.Status is NeteaseMemoryStatus.ProcessNotFound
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

    /// <summary>
    /// Records the read classification, refreshes the diagnostics snapshot and
    /// logs only on state transitions or backoff tier changes (never per tick).
    /// </summary>
    private void RecordRead(NeteaseMemoryStatus status, NeteaseMemorySession session, string detail)
    {
        var backoff = status is NeteaseMemoryStatus.AttachFailed or NeteaseMemoryStatus.ScanFailed;
        var backoffDelay = backoff ? session.BackoffDelay : (TimeSpan?)null;

        NeteaseMemoryStatus? previous;
        lock (_gate)
        {
            previous = _lastStatus;
            _lastStatus = status;
            _lastBackoffDelay = backoffDelay;
        }

        if (status == NeteaseMemoryStatus.Hit)
        {
            if (!_lastHit)
            {
                AppLog.Info("NetEase memory clock read succeeded.");
            }

            _lastHit = true;
            _lastFailureTier = null;
            return;
        }

        _lastHit = false;

        switch (status)
        {
            case NeteaseMemoryStatus.ThirtyTwoBit:
                if (!_thirtyTwoBitNotified)
                {
                    _thirtyTwoBitNotified = true;
                    AppLog.Warn("NetEase client is 32-bit; process memory was not read.");
                    ThirtyTwoBitDetected?.Invoke();
                }

                break;

            case NeteaseMemoryStatus.ProcessNotFound:
                if (previous != NeteaseMemoryStatus.ProcessNotFound)
                {
                    AppLog.Warn($"NetEase memory clock: cloudmusic process not found ({detail}).");
                }

                _lastFailureTier = null;
                break;

            case NeteaseMemoryStatus.AttachFailed:
            case NeteaseMemoryStatus.ScanFailed:
                var tier = session.BackoffTierIndex;
                if (_lastFailureTier != tier)
                {
                    AppLog.Warn(
                        $"NetEase memory clock read failed: {detail}; backoff tier {tier + 1}, "
                        + $"next retry in {session.BackoffDelay.TotalSeconds:F0}s.");
                    _lastFailureTier = tier;
                }

                break;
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
        _latest = null;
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
