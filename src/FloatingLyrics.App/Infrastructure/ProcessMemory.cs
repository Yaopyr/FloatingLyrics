using System.Diagnostics;
using System.Runtime.InteropServices;

namespace FloatingLyrics.App.Infrastructure;

/// <summary>
/// Reads the process counters Task Manager shows, so reclaim logs and periodic
/// diagnostics can be compared with it directly.
/// </summary>
internal static class ProcessMemory
{
    /// <summary>
    /// Private working set in bytes, or null when the OS only fills the EX
    /// layout (which has no field for it). Null means unavailable, not zero.
    /// </summary>
    public static long? GetPrivateWorkingSetBytes()
    {
        if (TryGetCounters(out PROCESS_MEMORY_COUNTERS_EX2 counters))
        {
            return (long)counters.PrivateWorkingSetSize;
        }

        // EX has no PrivateWorkingSetSize; callers print n/a for null.
        return null;
    }

    public static long? GetPrivateBytes()
    {
        if (TryGetCounters(out PROCESS_MEMORY_COUNTERS_EX2 ex2))
        {
            return (long)ex2.PrivateUsage;
        }

        return TryGetCountersEx(out var ex) ? (long)ex.PrivateUsage : null;
    }

    public static int GetHandleCount()
    {
        using var process = Process.GetCurrentProcess();
        return process.HandleCount;
    }

    /// <summary>Formats a byte count for the logs; null (unavailable) prints n/a.</summary>
    public static string FormatMegabytes(long? bytes) =>
        bytes is { } value ? $"{value / (1024.0 * 1024.0):F1} MB" : "n/a";

    private static bool TryGetCounters(out PROCESS_MEMORY_COUNTERS_EX2 counters)
    {
        counters = new PROCESS_MEMORY_COUNTERS_EX2
        {
            cb = (uint)Marshal.SizeOf<PROCESS_MEMORY_COUNTERS_EX2>(),
        };

        return NativeMethods.GetProcessMemoryInfo(
            NativeMethods.GetCurrentProcess(),
            ref counters,
            counters.cb);
    }

    private static bool TryGetCountersEx(out PROCESS_MEMORY_COUNTERS_EX counters)
    {
        counters = new PROCESS_MEMORY_COUNTERS_EX
        {
            cb = (uint)Marshal.SizeOf<PROCESS_MEMORY_COUNTERS_EX>(),
        };

        return NativeMethods.GetProcessMemoryInfo(
            NativeMethods.GetCurrentProcess(),
            ref counters,
            counters.cb);
    }

    // PrivateWorkingSetSize only exists in the EX2 layout, which the OS fills
    // on Windows 10 22H2+ and Windows 11 22H2+ (with the Sept 2023 cumulative
    // update). Older supported builds fall back to EX, which has no field for
    // the private working set.
    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_MEMORY_COUNTERS_EX2
    {
        public uint cb;
        public uint PageFaultCount;
        public nuint PeakWorkingSetSize;
        public nuint WorkingSetSize;
        public nuint QuotaPeakPagedPoolUsage;
        public nuint QuotaPagedPoolUsage;
        public nuint QuotaPeakNonPagedPoolUsage;
        public nuint QuotaNonPagedPoolUsage;
        public nuint PagefileUsage;
        public nuint PeakPagefileUsage;
        public nuint PrivateUsage;
        public nuint PrivateWorkingSetSize;
        public ulong SharedCommitUsage;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_MEMORY_COUNTERS_EX
    {
        public uint cb;
        public uint PageFaultCount;
        public nuint PeakWorkingSetSize;
        public nuint WorkingSetSize;
        public nuint QuotaPeakPagedPoolUsage;
        public nuint QuotaPagedPoolUsage;
        public nuint QuotaPeakNonPagedPoolUsage;
        public nuint QuotaNonPagedPoolUsage;
        public nuint PagefileUsage;
        public nuint PeakPagefileUsage;
        public nuint PrivateUsage;
    }

    private static class NativeMethods
    {
        [DllImport("kernel32.dll")]
        internal static extern IntPtr GetCurrentProcess();

        [DllImport("psapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetProcessMemoryInfo(
            IntPtr process,
            ref PROCESS_MEMORY_COUNTERS_EX2 counters,
            uint size);

        [DllImport("psapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetProcessMemoryInfo(
            IntPtr process,
            ref PROCESS_MEMORY_COUNTERS_EX counters,
            uint size);
    }
}
