using System.Runtime.InteropServices;
using FloatingLyrics.Core.Netease.MemoryClock;

namespace FloatingLyrics.App.Infrastructure.NeteaseMemory;

/// <summary>
/// Read-only memory access to another process. The handle is opened with
/// <c>PROCESS_VM_READ</c>; <c>PROCESS_QUERY_LIMITED_INFORMATION</c> is added
/// only so <c>IsWow64Process2</c> can report the process bitness — it grants no
/// memory-write access and the handle stays read-only. The only read primitive
/// is <see cref="ReadProcessMemory"/>. No write, remote-allocation,
/// remote-thread or injection API is P/Invoked here (ADR-0001).
/// </summary>
internal sealed class Win32ProcessMemory : IDisposable, IMemoryReader
{
    private const uint ProcessVmRead = 0x00000010;
    private const uint ProcessQueryLimitedInformation = 0x00001000;

    private IntPtr _process;
    private bool _disposed;

    private Win32ProcessMemory(IntPtr process)
    {
        _process = process;
    }

    public static Win32ProcessMemory? Open(int processId, out string error)
    {
        error = string.Empty;
        var handle = NativeMethods.OpenProcess(
            ProcessVmRead | ProcessQueryLimitedInformation,
            false,
            (uint)processId);

        if (handle == IntPtr.Zero)
        {
            error = $"OpenProcess failed with error {Marshal.GetLastWin32Error()}";
            return null;
        }

        return new Win32ProcessMemory(handle);
    }

    public IntPtr Handle => _process;

    public bool TryReadBytes(nuint address, Span<byte> destination)
    {
        if (_disposed || destination.Length == 0)
        {
            return false;
        }

        unsafe
        {
            fixed (byte* buffer = destination)
            {
                return NativeMethods.ReadProcessMemory(
                    _process,
                    (IntPtr)address,
                    (IntPtr)buffer,
                    (nuint)destination.Length,
                    out _);
            }
        }
    }

    public bool TryReadInt32(nuint address, out int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        value = 0;
        if (!TryReadBytes(address, bytes))
        {
            return false;
        }

        value = BitConverter.ToInt32(bytes);
        return true;
    }

    public bool TryReadInt64(nuint address, out long value)
    {
        Span<byte> bytes = stackalloc byte[8];
        value = 0;
        if (!TryReadBytes(address, bytes))
        {
            return false;
        }

        value = BitConverter.ToInt64(bytes);
        return true;
    }

    public bool TryReadUInt64(nuint address, out ulong value)
    {
        Span<byte> bytes = stackalloc byte[8];
        value = 0;
        if (!TryReadBytes(address, bytes))
        {
            return false;
        }

        value = BitConverter.ToUInt64(bytes);
        return true;
    }

    public bool TryReadDouble(nuint address, out double value)
    {
        Span<byte> bytes = stackalloc byte[8];
        value = 0;
        if (!TryReadBytes(address, bytes))
        {
            return false;
        }

        value = BitConverter.ToDouble(bytes);
        return true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_process != IntPtr.Zero)
        {
            NativeMethods.CloseHandle(_process);
            _process = IntPtr.Zero;
        }
    }

    private static class NativeMethods
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool ReadProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, IntPtr lpBuffer, nuint nSize, out nuint lpNumberOfBytesRead);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CloseHandle(IntPtr hObject);
    }
}
