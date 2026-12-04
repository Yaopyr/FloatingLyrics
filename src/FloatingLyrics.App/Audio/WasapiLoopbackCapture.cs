using System.Runtime.InteropServices;
using FloatingLyrics.App.Infrastructure;

namespace FloatingLyrics.App.Audio;

/// <summary>
/// Receives interleaved float samples from <see cref="WasapiLoopbackCapture"/>.
/// Calls happen on the background capture thread; implementations must consume
/// the span synchronously and must not retain it.
/// </summary>
public interface ILoopbackPacketSink
{
    void OnSamples(ReadOnlySpan<float> interleaved);
    void OnSilence(int frameCount);
}

/// <summary>
/// Raised when a WASAPI/COM call fails. The failing <c>HRESULT</c> is kept in
/// <see cref="ErrorCode"/> so callers can report it without parsing messages.
/// </summary>
public sealed class WasapiLoopbackCaptureException : Exception
{
    public int ErrorCode { get; }

    public WasapiLoopbackCaptureException(int errorCode)
        : base($"WASAPI 调用失败 (0x{errorCode:X8})")
    {
        ErrorCode = errorCode;
    }

    public WasapiLoopbackCaptureException(int errorCode, string message)
        : base($"{message} (0x{errorCode:X8})")
    {
        ErrorCode = errorCode;
    }
}

/// <summary>
/// Hand-written WASAPI shared-mode loopback capture of the default render device.
/// Samples are handed to the sink as spans over the native buffer, so no managed
/// array is allocated per packet.
/// </summary>
public sealed class WasapiLoopbackCapture : IDisposable
{
    private const int EDataFlowRender = 0;
    private const int ERoleConsole = 0;
    private const int ClsCtxAll = 23;

    private const int AudioClientShareModeShared = 0;
    private const int AudclntStreamFlagsLoopback = 0x00020000;
    private const int AudclntSBufferEmpty = 0x08890001;
    private const int AudclntBufferFlagsSilent = 0x00000002;
    private const int AudclntEUnsupportedFormat = unchecked((int)0x88890008);
    private const int EFail = unchecked((int)0x80004005);
    private const int ENoInterface = unchecked((int)0x80004002);

    private const int WaveFormatIeeeFloat = 3;
    private const int WaveFormatExtensible = 0xFFFE;
    private const int WaveFormatExtensibleSubFormatOffset = 24;
    private const int PollMilliseconds = 10;
    private const int StopJoinMilliseconds = 500;

    private static readonly Guid KsDataFormatSubTypeIeeeFloat = new("00000003-0000-0010-8000-00AA00389B71");

    private readonly ILoopbackPacketSink _sink;
    private readonly ManualResetEventSlim _stopSignal = new(false);

    private IMMDeviceEnumerator? _enumerator;
    private IMMDevice? _device;
    private IAudioClient? _audioClient;
    private IAudioCaptureClient? _captureClient;
    private IntPtr _mixFormat;
    private Thread? _thread;
    private bool _isRunning;
    private bool _disposed;

    public WasapiLoopbackCapture(ILoopbackPacketSink sink)
    {
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
    }

    public int SampleRate { get; private set; }

    public int Channels { get; private set; }

    public bool IsRunning => Volatile.Read(ref _isRunning);

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsRunning)
        {
            return;
        }

        try
        {
            Initialize();
            _stopSignal.Reset();
            Volatile.Write(ref _isRunning, true);
            _thread = new Thread(CaptureLoop)
            {
                IsBackground = true,
                Name = "WASAPI loopback capture",
            };
            _thread.Start();
        }
        catch (WasapiLoopbackCaptureException)
        {
            Volatile.Write(ref _isRunning, false);
            ReleaseResources();
            throw;
        }
        catch (COMException ex)
        {
            Volatile.Write(ref _isRunning, false);
            ReleaseResources();
            throw new WasapiLoopbackCaptureException(ex.HResult, "COM 初始化失败");
        }
    }

    public void Stop()
    {
        // Stop is idempotent: calling it after Dispose (or from a second owner)
        // must be a harmless no-op instead of touching disposed state.
        if (_disposed)
        {
            return;
        }

        _stopSignal.Set();

        var thread = _thread;
        if (thread is not null && thread.IsAlive && !thread.Join(StopJoinMilliseconds))
        {
            // The capture thread still holds the COM interfaces; releasing them here
            // would race its next GetBuffer call into an access violation. Keep the
            // state running and leave cleanup to a later Stop/Dispose or the GC.
            AppLog.Error("WASAPI 采集线程未在 500ms 内退出，跳过 COM 释放");
            return;
        }

        try
        {
            if (_audioClient is not null)
            {
                var result = _audioClient.Stop();
                if (result < 0)
                {
                    AppLog.Error(
                        "IAudioClient::Stop 失败",
                        new WasapiLoopbackCaptureException(result, "IAudioClient::Stop"));
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("IAudioClient::Stop 异常", ex);
        }
        finally
        {
            Volatile.Write(ref _isRunning, false);
            try
            {
                ReleaseResources();
            }
            catch (Exception ex)
            {
                AppLog.Error("释放 WASAPI COM 资源失败", ex);
            }
            finally
            {
                Interlocked.Exchange(ref _thread, null);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            // Stop before flipping _disposed so its guard does not skip teardown.
            Stop();
        }
        finally
        {
            _disposed = true;

            // Disposing the event while the capture thread still waits on it would
            // fault that thread; only tear it down once the thread has been reaped.
            if (_thread is null)
            {
                _stopSignal.Dispose();
            }
        }
    }

    private void Initialize()
    {
        _enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
        ThrowIfFailed(
            _enumerator.GetDefaultAudioEndpoint(EDataFlowRender, ERoleConsole, out var device),
            "IMMDeviceEnumerator::GetDefaultAudioEndpoint");
        _device = device ?? throw new WasapiLoopbackCaptureException(
            EFail,
            "默认渲染设备不可用");

        var audioClientId = typeof(IAudioClient).GUID;
        ThrowIfFailed(
            _device.Activate(ref audioClientId, ClsCtxAll, IntPtr.Zero, out var audioClientObject),
            "IMMDevice::Activate");
        _audioClient = audioClientObject as IAudioClient
            ?? throw new WasapiLoopbackCaptureException(ENoInterface, "无法获取 IAudioClient");

        ThrowIfFailed(_audioClient.GetMixFormat(out var format), "IAudioClient::GetMixFormat");
        _mixFormat = format;
        ReadMixFormat(format, out var sampleRate, out var channels);
        SampleRate = sampleRate;
        Channels = channels;

        ThrowIfFailed(
            _audioClient.Initialize(
                AudioClientShareModeShared,
                AudclntStreamFlagsLoopback,
                0,
                0,
                format,
                IntPtr.Zero),
            "IAudioClient::Initialize");

        var captureClientId = typeof(IAudioCaptureClient).GUID;
        ThrowIfFailed(
            _audioClient.GetService(ref captureClientId, out var captureClientObject),
            "IAudioClient::GetService");
        _captureClient = captureClientObject as IAudioCaptureClient
            ?? throw new WasapiLoopbackCaptureException(ENoInterface, "无法获取 IAudioCaptureClient");

        ThrowIfFailed(_audioClient.Start(), "IAudioClient::Start");
    }

    private void CaptureLoop()
    {
        try
        {
            var captureClient = _captureClient
                ?? throw new WasapiLoopbackCaptureException(EFail, "采集客户端未初始化");

            while (!_stopSignal.IsSet)
            {
                ThrowIfFailed(
                    captureClient.GetNextPacketSize(out var packetFrames),
                    "IAudioCaptureClient::GetNextPacketSize");
                if (packetFrames == 0)
                {
                    _stopSignal.Wait(PollMilliseconds);
                    continue;
                }

                while (packetFrames > 0 && !_stopSignal.IsSet)
                {
                    var result = captureClient.GetBuffer(
                        out var data,
                        out var frames,
                        out var flags,
                        out _,
                        out _);
                    if (result == AudclntSBufferEmpty)
                    {
                        _stopSignal.Wait(PollMilliseconds);
                        break;
                    }

                    ThrowIfFailed(result, "IAudioCaptureClient::GetBuffer");

                    if (frames > 0)
                    {
                        if ((flags & AudclntBufferFlagsSilent) != 0)
                        {
                            _sink.OnSilence(frames);
                        }
                        else
                        {
                            unsafe
                            {
                                _sink.OnSamples(new ReadOnlySpan<float>((void*)data, frames * Channels));
                            }
                        }
                    }

                    ThrowIfFailed(
                        captureClient.ReleaseBuffer(frames),
                        "IAudioCaptureClient::ReleaseBuffer");
                    ThrowIfFailed(
                        captureClient.GetNextPacketSize(out packetFrames),
                        "IAudioCaptureClient::GetNextPacketSize");
                }
            }
        }
        catch (Exception ex)
        {
            // A capture failure must never escape the background thread, otherwise
            // the whole process (including the overlay) would terminate.
            AppLog.Error("WASAPI 采集线程异常退出", ex);
        }
        finally
        {
            Volatile.Write(ref _isRunning, false);
        }
    }

    private static void ReadMixFormat(IntPtr formatPointer, out int sampleRate, out int channels)
    {
        if (formatPointer == IntPtr.Zero)
        {
            throw new WasapiLoopbackCaptureException(AudclntEUnsupportedFormat, "混音格式为空");
        }

        var format = Marshal.PtrToStructure<WaveFormatEx>(formatPointer);
        var isFloat = format.FormatTag == WaveFormatIeeeFloat;
        if (format.FormatTag == WaveFormatExtensible)
        {
            var subFormat = Marshal.PtrToStructure<Guid>(
                IntPtr.Add(formatPointer, WaveFormatExtensibleSubFormatOffset));
            isFloat = subFormat == KsDataFormatSubTypeIeeeFloat;
        }

        if (!isFloat || format.BitsPerSample != 32 || format.Channels == 0 || format.SamplesPerSec == 0)
        {
            throw new WasapiLoopbackCaptureException(AudclntEUnsupportedFormat, "不支持的混音格式");
        }

        sampleRate = (int)format.SamplesPerSec;
        channels = format.Channels;
    }

    private void ReleaseResources()
    {
        if (_mixFormat != IntPtr.Zero)
        {
            Marshal.FreeCoTaskMem(_mixFormat);
            _mixFormat = IntPtr.Zero;
        }

        ReleaseComObject(ref _captureClient);
        ReleaseComObject(ref _audioClient);
        ReleaseComObject(ref _device);
        ReleaseComObject(ref _enumerator);
    }

    private static void ReleaseComObject<T>(ref T? comObject)
        where T : class
    {
        var value = comObject;
        comObject = null;
        if (value is not null && Marshal.IsComObject(value))
        {
            Marshal.ReleaseComObject(value);
        }
    }

    private static void ThrowIfFailed(int result, string operation)
    {
        if (result < 0)
        {
            throw new WasapiLoopbackCaptureException(result, operation);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveFormatEx
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSec;
        public uint AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort Size;
    }

    [ComImport]
    [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorComObject
    {
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig]
        int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);

        [PreserveSig]
        int GetDefaultAudioEndpoint(
            int dataFlow,
            int role,
            [MarshalAs(UnmanagedType.Interface)] out IMMDevice? device);

        [PreserveSig]
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice? device);

        [PreserveSig]
        int RegisterEndpointNotificationCallback(IntPtr client);

        [PreserveSig]
        int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig]
        int Activate(
            ref Guid iid,
            int clsCtx,
            IntPtr activationParams,
            [MarshalAs(UnmanagedType.IUnknown)] out object? instance);

        [PreserveSig]
        int OpenPropertyStore(int access, out IntPtr properties);

        [PreserveSig]
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);

        [PreserveSig]
        int GetState(out int state);
    }

    [ComImport]
    [Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig]
        int Initialize(
            int shareMode,
            int streamFlags,
            long bufferDuration,
            long periodicity,
            IntPtr format,
            IntPtr audioSessionGuid);

        [PreserveSig]
        int GetBufferSize(out uint bufferFrameCount);

        [PreserveSig]
        int GetStreamLatency(out long latency);

        [PreserveSig]
        int GetCurrentPadding(out uint padding);

        [PreserveSig]
        int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closestMatch);

        [PreserveSig]
        int GetMixFormat(out IntPtr deviceFormat);

        [PreserveSig]
        int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);

        [PreserveSig]
        int Start();

        [PreserveSig]
        int Stop();

        [PreserveSig]
        int Reset();

        [PreserveSig]
        int SetEventHandle(IntPtr eventHandle);

        [PreserveSig]
        int GetService(
            ref Guid iid,
            [MarshalAs(UnmanagedType.IUnknown)] out object? service);
    }

    [ComImport]
    [Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig]
        int GetBuffer(
            out IntPtr data,
            out int frameCount,
            out int flags,
            out long devicePosition,
            out long qpcPosition);

        [PreserveSig]
        int ReleaseBuffer(int frameCount);

        [PreserveSig]
        int GetNextPacketSize(out int frameCount);
    }
}
