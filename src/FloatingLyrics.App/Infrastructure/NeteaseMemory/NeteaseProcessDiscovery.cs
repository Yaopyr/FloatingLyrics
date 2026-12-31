using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace FloatingLyrics.App.Infrastructure.NeteaseMemory;

/// <summary>
/// Locates the NetEase cloudmusic process to read. Process enumeration and
/// module listing go through ToolHelp snapshots (no process handle required);
/// the actual memory read handle is opened separately by <see cref="Win32ProcessMemory"/>.
/// </summary>
internal static class NeteaseProcessDiscovery
{
    private const string BrowserHostWindowClass = "OrpheusBrowserHost";
    private const string CloudMusicModuleName = "cloudmusic.dll";

    private const uint Th32csSnapModule = 0x00000008;
    private const uint Th32csSnapModule32 = 0x00000010;
    private static readonly IntPtr InvalidHandleValue = new(-1);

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

    /// <summary>Returns the <c>cloudmusic.dll</c> module base and size, or null when absent.</summary>
    public static (nuint Base, ulong Size)? FindCloudMusicModule(int processId)
    {
        var snapshot = NativeMethods.CreateToolhelp32Snapshot(
            Th32csSnapModule | Th32csSnapModule32,
            (uint)processId);
        if (snapshot == InvalidHandleValue)
        {
            return null;
        }

        try
        {
            var entry = new MODULEENTRY32W { DwSize = (uint)Marshal.SizeOf<MODULEENTRY32W>() };
            if (!NativeMethods.Module32First(snapshot, ref entry))
            {
                return null;
            }

            do
            {
                if (string.Equals(entry.SzModule, CloudMusicModuleName, StringComparison.OrdinalIgnoreCase))
                {
                    return ((nuint)entry.ModBaseAddr, entry.ModBaseSize);
                }
            }
            while (NativeMethods.Module32Next(snapshot, ref entry));

            return null;
        }
        finally
        {
            NativeMethods.CloseHandle(snapshot);
        }
    }

    /// <summary>Reports the process machine identifier via <see cref="NativeMethods.IsWow64Process2"/>.</summary>
    public static bool TryGetProcessMachine(IntPtr processHandle, out ushort processMachine)
    {
        return NativeMethods.IsWow64Process2(processHandle, out processMachine, out _);
    }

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

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MODULEENTRY32W
    {
        public uint DwSize;
        public uint Th32ModuleId;
        public uint GlblcntUsage;
        public uint ProccntUsage;
        public IntPtr ModBaseAddr;
        public uint ModBaseSize;
        public IntPtr HModule;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string SzModule;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string SzExePath;
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    private static class NativeMethods
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool Module32First(IntPtr hSnapshot, ref MODULEENTRY32W lpModuleEntry);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool Module32Next(IntPtr hSnapshot, ref MODULEENTRY32W lpModuleEntry);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsWow64Process2(IntPtr process, out ushort processMachine, out ushort nativeMachine);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool EnumWindows(EnumWindowsProc enumProc, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        internal static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int lpdwProcessId);
    }
}
