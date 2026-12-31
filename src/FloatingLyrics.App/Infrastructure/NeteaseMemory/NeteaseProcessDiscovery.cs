using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace FloatingLyrics.App.Infrastructure.NeteaseMemory;

/// <summary>
/// Locates the NetEase cloudmusic process and its <c>cloudmusic.dll</c> module.
/// Process enumeration needs no process handle; module enumeration runs through
/// psapi against the read-only handle opened by <see cref="Win32ProcessMemory"/>.
/// </summary>
internal static class NeteaseProcessDiscovery
{
    private const string BrowserHostWindowClass = "OrpheusBrowserHost";
    private const string CloudMusicModuleName = "cloudmusic.dll";

    private const ushort MachineAmd64 = 0x8664;
    private const ushort MachineI386 = 0x14C;
    private const uint ListModulesAll = 0x03;

    public static IReadOnlyList<NeteaseProcessCandidate> Discover()
    {
        var browserHostProcessIds = GetBrowserHostProcessIds();
        var candidates = new List<NeteaseProcessCandidate>();

        Process[] processes;
        try
        {
            processes = Process.GetProcessesByName("cloudmusic");
        }
        catch
        {
            return candidates;
        }

        foreach (var process in processes)
        {
            using (process)
            {
                DateTimeOffset startTime;
                try
                {
                    startTime = process.StartTime;
                }
                catch
                {
                    startTime = DateTimeOffset.MaxValue;
                }

                candidates.Add(new NeteaseProcessCandidate(
                    process.Id,
                    browserHostProcessIds.Contains(process.Id),
                    startTime));
            }
        }

        return candidates;
    }

    /// <summary>Returns the <c>cloudmusic.dll</c> module base and image size, or null when absent.</summary>
    public static (nuint Base, ulong Size)? FindCloudMusicModule(IntPtr processHandle)
    {
        IntPtr[] modules = new IntPtr[512];
        if (!NativeMethods.EnumProcessModulesEx(
                processHandle,
                modules,
                (uint)(modules.Length * IntPtr.Size),
                out var needed,
                ListModulesAll))
        {
            return null;
        }

        var count = (int)(needed / (nuint)IntPtr.Size);
        for (var index = 0; index < count; index++)
        {
            var name = new StringBuilder(256);
            NativeMethods.GetModuleBaseNameW(processHandle, modules[index], name, (uint)name.Capacity);
            if (!string.Equals(name.ToString(), CloudMusicModuleName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (NativeMethods.GetModuleInformation(
                    processHandle,
                    modules[index],
                    out var info,
                    (uint)Marshal.SizeOf<MODULEINFO>()))
            {
                return ((nuint)info.BaseAddress.ToInt64(), info.SizeOfImage);
            }
        }

        return null;
    }

    /// <summary>Reports the process and native machine identifiers via <see cref="NativeMethods.IsWow64Process2"/>.</summary>
    public static bool TryGetProcessMachine(IntPtr processHandle, out ushort processMachine, out ushort nativeMachine)
    {
        return NativeMethods.IsWow64Process2(processHandle, out processMachine, out nativeMachine);
    }

    /// <summary>True when the process machine identifier is the 32-bit x86 target.</summary>
    public static bool Is32Bit(ushort processMachine) => processMachine == MachineI386;

    /// <summary>True when the process machine identifier indicates a native 64-bit process.</summary>
    public static bool IsNative64Bit(ushort processMachine, ushort nativeMachine) =>
        processMachine == MachineAmd64 || (processMachine == 0 && nativeMachine == MachineAmd64);

    private static HashSet<int> GetBrowserHostProcessIds()
    {
        var result = new HashSet<int>();
        var handle = GCHandle.Alloc(result);
        try
        {
            NativeMethods.EnumWindows(CollectBrowserHostProcessId, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        return result;
    }

    private static bool CollectBrowserHostProcessId(IntPtr hwnd, IntPtr lParam)
    {
        var handle = GCHandle.FromIntPtr(lParam);
        var result = (HashSet<int>)handle.Target!;

        var builder = new StringBuilder(256);
        NativeMethods.GetClassName(hwnd, builder, builder.Capacity);
        if (string.Equals(builder.ToString(), BrowserHostWindowClass, StringComparison.Ordinal))
        {
            NativeMethods.GetWindowThreadProcessId(hwnd, out var processId);
            result.Add(processId);
        }

        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MODULEINFO
    {
        public IntPtr BaseAddress;
        public uint SizeOfImage;
        public IntPtr EntryPoint;
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    private static class NativeMethods
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsWow64Process2(IntPtr process, out ushort processMachine, out ushort nativeMachine);

        [DllImport("psapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool EnumProcessModulesEx(
            IntPtr hProcess,
            [Out] IntPtr[] lphModule,
            uint cb,
            out uint lpcbNeeded,
            uint dwFilterFlag);

        [DllImport("psapi.dll", CharSet = CharSet.Unicode)]
        internal static extern uint GetModuleBaseNameW(IntPtr hProcess, IntPtr hModule, StringBuilder lpBaseName, uint nSize);

        [DllImport("psapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetModuleInformation(IntPtr hProcess, IntPtr hModule, out MODULEINFO lpmodinfo, uint cb);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool EnumWindows(EnumWindowsProc enumProc, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        internal static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int lpdwProcessId);
    }
}
