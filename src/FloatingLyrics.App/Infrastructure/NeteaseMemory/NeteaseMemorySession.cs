using FloatingLyrics.Core.Netease.MemoryClock;

namespace FloatingLyrics.App.Infrastructure.NeteaseMemory;

/// <summary>
/// Owns the attach lifecycle for one NetEase memory-clock consumer: process
/// discovery, the read-only process handle, the located <c>cloudmusic.dll</c>
/// module, the Core reader, and the backoff ladder. This ticket wires the probe;
/// the sampling loop and arbitration belong to later tickets.
/// </summary>
public sealed class NeteaseMemorySession : IDisposable
{
    private readonly MemoryClockBackoff _backoff = new();
    private readonly string? _fault;
    private Win32ProcessMemory? _memory;
    private int? _attachedProcessId;
    private MemoryModule? _module;
    private int _lastStatus;

    public NeteaseMemorySession()
    {
        _fault = Environment.GetEnvironmentVariable("FL_NETEASE_MEMORY_FAULT");
        if (!string.IsNullOrWhiteSpace(_fault))
        {
            AppLog.Info($"Netease memory fault injection enabled: {_fault}");
        }
    }

    /// <summary>Current sampling cadence, based on the last known playback status.</summary>
    public TimeSpan CurrentCadence => MemoryClockCadence.ForStatus(_lastStatus);

    /// <summary>Current backoff delay from the retry ladder.</summary>
    public TimeSpan BackoffDelay => _backoff.CurrentDelay;

    /// <summary>Zero-based index of the current retry ladder tier, for diagnostics.</summary>
    public int BackoffTierIndex => _backoff.TierIndex;

    public NeteaseMemoryReadResult ReadOnce()
    {
        var candidates = NeteaseProcessDiscovery.Discover();
        if (candidates.Count == 0)
        {
            return Miss(NeteaseMemoryStatus.ProcessNotFound, "未找到 cloudmusic 进程");
        }

        // Prefer the process owning the OrpheusBrowserHost main window; otherwise
        // fall back to the earliest started candidate.
        var selected = candidates.FirstOrDefault(c => c.OwnsBrowserHost)
            ?? candidates.OrderBy(c => c.StartTime).First();

        if (string.Equals(_fault, "attach-fail", StringComparison.OrdinalIgnoreCase))
        {
            return Miss(NeteaseMemoryStatus.AttachFailed, "故障注入: attach-fail");
        }

        if (_attachedProcessId != selected.ProcessId)
        {
            // Process restart: drop the old handle and reset the backoff ladder.
            _backoff.Reset();
            CloseAttachment();

            _memory = Win32ProcessMemory.Open(selected.ProcessId, out var openError);
            if (_memory is null)
            {
                return Miss(NeteaseMemoryStatus.AttachFailed, openError);
            }

            if (!NeteaseProcessDiscovery.TryGetProcessMachine(_memory.Handle, out var processMachine, out var nativeMachine))
            {
                CloseAttachment();
                return Miss(NeteaseMemoryStatus.AttachFailed, "无法判定进程位数");
            }

            if (NeteaseProcessDiscovery.Is32Bit(processMachine))
            {
                CloseAttachment();
                return Miss(NeteaseMemoryStatus.ThirtyTwoBit, "32 位客户端，未读取");
            }

            if (!NeteaseProcessDiscovery.IsNative64Bit(processMachine, nativeMachine))
            {
                CloseAttachment();
                return Miss(NeteaseMemoryStatus.ScanFailed, $"未知进程机器类型 0x{processMachine:X}");
            }

            _attachedProcessId = selected.ProcessId;
            _module = NeteaseProcessDiscovery.FindCloudMusicModule(_memory.Handle) is { } module
                ? new MemoryModule((nuint)module.Base, module.Size)
                : null;
        }

        if (_module is null || _memory is null)
        {
            return Miss(NeteaseMemoryStatus.ScanFailed, "未定位 cloudmusic.dll 模块");
        }

        var reader = new NeteaseMemoryReader(_memory, _module.Value);
        var result = reader.Read();

        if (string.Equals(_fault, "pattern-miss", StringComparison.OrdinalIgnoreCase))
        {
            return Miss(NeteaseMemoryStatus.ScanFailed, "故障注入: pattern-miss");
        }

        switch (result.Outcome)
        {
            case MemoryClockReadOutcome.Hit:
                _backoff.RecordSuccess();
                _lastStatus = result.Snapshot!.Status;
                return new NeteaseMemoryReadResult(NeteaseMemoryStatus.Hit, result.Snapshot, string.Empty);

            case MemoryClockReadOutcome.ThirtyTwoBit:
                return Miss(NeteaseMemoryStatus.ThirtyTwoBit, "32 位客户端，未读取");

            case MemoryClockReadOutcome.PatternMiss:
                _backoff.RecordFailure();
                return Miss(NeteaseMemoryStatus.ScanFailed, "特征码唯一匹配失败");

            default:
                _backoff.RecordFailure();
                return Miss(NeteaseMemoryStatus.ScanFailed, "模块 PE 校验失败");
        }
    }

    public void Dispose()
    {
        CloseAttachment();
    }

    private void CloseAttachment()
    {
        _memory?.Dispose();
        _memory = null;
        _attachedProcessId = null;
        _module = null;
    }

    private static NeteaseMemoryReadResult Miss(NeteaseMemoryStatus status, string detail) =>
        new(status, null, detail);
}
