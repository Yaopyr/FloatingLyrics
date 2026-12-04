using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.Core.Audio;

namespace FloatingLyrics.App.Audio;

/// <summary>
/// Owns the WASAPI loopback capture lifecycle and exposes the latest music energy
/// snapshot. UI-facing calls stay non-blocking: activation only starts capture,
/// deactivation closes a debounced gate, and the housekeeping timer performs the
/// actual stop. The capture thread never touches the WPF dispatcher.
/// </summary>
public sealed class MusicEnergyService : IMusicEnergySource, IDisposable
{
    private const int HousekeepingIntervalMs = 250;
    private const int RetryDelayMs = 5_000;
    private const int FailureLogThrottleMs = 30_000;

    private static readonly TimeSpan AvailabilityFallback = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan StopDebounce = TimeSpan.FromSeconds(2);

    private readonly object _sync = new();
    private readonly MusicAvailabilityTracker _availability = new(AvailabilityFallback);
    private readonly MusicCaptureGate _gate = new(StopDebounce);
    private readonly System.Threading.Timer _housekeeping;

    private WasapiLoopbackCapture? _capture;
    private MusicEnergyAnalyzer? _analyzer;
    private double _level;
    private double _punch;
    private long _retryAfterTick;
    private long _lastFailureLogTick;
    private bool _disposed;

    public MusicEnergyService()
    {
        _housekeeping = new System.Threading.Timer(
            OnHousekeeping,
            null,
            Timeout.Infinite,
            Timeout.Infinite);
    }

    public void SetActive(bool active)
    {
        if (Volatile.Read(ref _disposed))
        {
            return;
        }

        try
        {
            var now = Environment.TickCount64;
            _gate.SetDesired(active, now);
            if (active)
            {
                EnsureRunning();
            }

            lock (_sync)
            {
                if (active)
                {
                    _housekeeping.Change(HousekeepingIntervalMs, HousekeepingIntervalMs);
                }
                else if (!_gate.IsOpen(now))
                {
                    _housekeeping.Change(Timeout.Infinite, Timeout.Infinite);
                }
            }
        }
        catch (Exception ex)
        {
            // Lifecycle work must never propagate to the UI thread.
            AppLog.Error("音乐能量服务状态切换失败", ex);
        }
    }

    public MusicEnergySnapshot Read()
    {
        var capture = Volatile.Read(ref _capture);
        var available = capture is not null
            && capture.IsRunning
            && _availability.IsAvailable(Environment.TickCount64);
        return new MusicEnergySnapshot(
            Volatile.Read(ref _level),
            Volatile.Read(ref _punch),
            available);
    }

    public void Dispose()
    {
        if (Volatile.Read(ref _disposed))
        {
            return;
        }

        Volatile.Write(ref _disposed, true);

        try
        {
            _housekeeping.Change(Timeout.Infinite, Timeout.Infinite);
        }
        catch (ObjectDisposedException)
        {
        }

        _housekeeping.Dispose();
        StopCapture();
    }

    private void OnHousekeeping(object? state)
    {
        if (Volatile.Read(ref _disposed))
        {
            return;
        }

        var now = Environment.TickCount64;
        if (_gate.IsOpen(now))
        {
            if (!IsRunning() && now >= Volatile.Read(ref _retryAfterTick))
            {
                EnsureRunning();
            }

            return;
        }

        StopCapture();

        lock (_sync)
        {
            try
            {
                if (!Volatile.Read(ref _disposed) && !_gate.IsOpen(Environment.TickCount64))
                {
                    _housekeeping.Change(Timeout.Infinite, Timeout.Infinite);
                }
            }
            catch (ObjectDisposedException)
            {
                // Disposed concurrently; the timer is already gone.
            }
        }
    }

    private void EnsureRunning()
    {
        lock (_sync)
        {
            if (Volatile.Read(ref _disposed))
            {
                return;
            }

            var existing = Volatile.Read(ref _capture);
            if (existing is not null && existing.IsRunning)
            {
                return;
            }

            // Every start attempt funnels through here, so the backoff must live
            // inside this critical section: SetActive(true) fires on the UI thread
            // for each sung glyph, and a failing COM init must not be retried per
            // event. The housekeeping timer keeps probing every 5 s.
            if (Environment.TickCount64 < Volatile.Read(ref _retryAfterTick))
            {
                return;
            }

            if (existing is not null)
            {
                // A capture left non-running by a failed or finished session: release
                // it before creating a fresh one.
                Volatile.Write(ref _capture, null);
                Volatile.Write(ref _analyzer, null);
                DisposeCapture(existing);
            }

            var capture = new WasapiLoopbackCapture(new PacketSink(this));
            // Assign before Start: the capture thread may call back as soon as it
            // starts, and the sink needs SampleRate/Channels (written inside Start).
            Volatile.Write(ref _capture, capture);

            try
            {
                capture.Start();
                AppLog.Info($"WASAPI 采集已启动：{capture.SampleRate} Hz，{capture.Channels} 声道");
            }
            catch (Exception ex)
            {
                Volatile.Write(ref _capture, null);
                Volatile.Write(ref _analyzer, null);
                LogStartFailure(ex);
                Volatile.Write(ref _retryAfterTick, Environment.TickCount64 + RetryDelayMs);
                DisposeCapture(capture);
            }
        }
    }

    private void StopCapture()
    {
        lock (_sync)
        {
            var capture = Volatile.Read(ref _capture);
            Volatile.Write(ref _capture, null);

            if (capture is not null)
            {
                try
                {
                    capture.Stop();
                }
                catch (Exception ex)
                {
                    AppLog.Error("停止 WASAPI 采集失败", ex);
                }
            }

            Volatile.Write(ref _analyzer, null);
            Volatile.Write(ref _level, 0);
            Volatile.Write(ref _punch, 0);
            _availability.Reset();

            if (capture is not null)
            {
                DisposeCapture(capture);
            }
        }
    }

    private bool IsRunning() => Volatile.Read(ref _capture)?.IsRunning == true;

    private void LogStartFailure(Exception exception)
    {
        var now = Environment.TickCount64;
        var last = Volatile.Read(ref _lastFailureLogTick);
        if (last != 0 && now - last < FailureLogThrottleMs)
        {
            return;
        }

        Volatile.Write(ref _lastFailureLogTick, now);
        if (exception is WasapiLoopbackCaptureException captureException)
        {
            AppLog.Warn($"WASAPI 采集启动失败 (0x{captureException.ErrorCode:X8})");
            return;
        }

        AppLog.Warn($"WASAPI 采集启动失败: {exception.GetType().Name}: {exception.Message}");
    }

    private static void DisposeCapture(WasapiLoopbackCapture capture)
    {
        try
        {
            capture.Dispose();
        }
        catch (Exception ex)
        {
            AppLog.Error("释放 WASAPI 采集器失败", ex);
        }
    }

    private void OnSamples(ReadOnlySpan<float> interleaved)
    {
        var analyzer = GetAnalyzer();
        if (analyzer is null)
        {
            return;
        }

        var frame = analyzer.Analyze(interleaved);
        Volatile.Write(ref _level, frame.Level);
        Volatile.Write(ref _punch, frame.Punch);
        if (!frame.IsSilent)
        {
            _availability.ReportAudible(Environment.TickCount64);
        }
    }

    private void OnSilence(int frameCount)
    {
        var analyzer = GetAnalyzer();
        if (analyzer is null)
        {
            return;
        }

        var frame = analyzer.Decay(frameCount);
        Volatile.Write(ref _level, frame.Level);
        Volatile.Write(ref _punch, frame.Punch);
    }

    private MusicEnergyAnalyzer? GetAnalyzer()
    {
        var analyzer = Volatile.Read(ref _analyzer);
        if (analyzer is not null)
        {
            return analyzer;
        }

        var capture = Volatile.Read(ref _capture);
        if (capture is null || capture.SampleRate <= 0 || capture.Channels <= 0)
        {
            return null;
        }

        // Lazy creation: SampleRate/Channels are only known once Start has run, and
        // the capture thread may invoke this before Start returns.
        var created = new MusicEnergyAnalyzer(capture.SampleRate, capture.Channels);
        return Interlocked.CompareExchange(ref _analyzer, created, null) ?? created;
    }

    private sealed class PacketSink : ILoopbackPacketSink
    {
        private readonly MusicEnergyService _owner;

        public PacketSink(MusicEnergyService owner) => _owner = owner;

        public void OnSamples(ReadOnlySpan<float> interleaved) => _owner.OnSamples(interleaved);

        public void OnSilence(int frameCount) => _owner.OnSilence(frameCount);
    }
}
