using System.Diagnostics;
using System.Runtime.InteropServices;

namespace FloatingLyrics.App.Infrastructure;

/// <summary>
/// Reads the process counters Task Manager shows, so reclaim logs and periodic
/// diagnostics can be compared with it directly.
/// </summary>
internal static class ProcessMemory
{
    public static long GetPrivateWorkingSetBytes() =>
        TryGetCounters(out var counters) ? (long)counters.PrivateWorkingSetSize : 0;

    public static long GetPrivateBytes() =>
        TryGetCounters(out var counters) ? (long)counters.PrivateUsage : 0;

    public static int GetHandleCount()
    {
        using var process = Process.GetCurrentProcess();
        return process.HandleCount;
    }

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

    // PrivateWorkingSetSize is only filled for the EX2 layout; the EX struct
    // stops at PrivateUsage. psapi fills EX2 on Windows 10 19041+.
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
    }
}
