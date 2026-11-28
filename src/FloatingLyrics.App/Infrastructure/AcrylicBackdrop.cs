using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace FloatingLyrics.App.Infrastructure;

/// <summary>
/// Applies the Windows acrylic material to a borderless WPF window. Windows 11
/// 22H2+ uses the DWM system backdrop with rounded corners and immersive dark
/// mode; older builds fall back to the accent blur policy. When every API is
/// unavailable the window keeps the dark tint supplied by its content so it
/// stays readable.
/// </summary>
public static class AcrylicBackdrop
{
    private const int MinSystemBackdropBuild = 22621;

    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaSystemBackdropType = 38;
    private const int DwmWindowCornerRound = 2;
    private const int DwmSystemBackdropTransientWindow = 3;

    private const int WcaAccentPolicy = 19;
    private const int AccentEnableAcrylicBlurBehind = 4;
    private const int AccentFlagDrawAllBorders = 2;

    // AABBGGRR: 60% opaque near-black tint behind the blur.
    private const int AcrylicGradientColor = unchecked((int)0x99000000);

    private static bool _systemBackdropLogged;
    private static bool _fallbackLogged;

    /// <summary>
    /// Call after the window source exists (typically from
    /// <c>SourceInitialized</c>).
    /// </summary>
    public static void Apply(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        try
        {
            if (Environment.OSVersion.Version.Build >= MinSystemBackdropBuild
                && TryApplySystemBackdrop(handle))
            {
                if (!_systemBackdropLogged)
                {
                    _systemBackdropLogged = true;
                    AppLog.Info("Acrylic backdrop applied through the DWM system backdrop.");
                }

                return;
            }

            if (TryApplyAccentBlur(handle))
            {
                if (!_fallbackLogged)
                {
                    _fallbackLogged = true;
                    AppLog.Info("Acrylic backdrop applied through the accent blur fallback.");
                }

                return;
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            AppLog.Warn($"Acrylic backdrop API unavailable: {ex.Message}");
        }

        if (!_fallbackLogged)
        {
            _fallbackLogged = true;
            AppLog.Warn("Acrylic backdrop unavailable; keeping the dark content tint.");
        }
    }

    private static bool TryApplySystemBackdrop(IntPtr handle)
    {
        var margins = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        if (NativeMethods.DwmExtendFrameIntoClientArea(handle, ref margins) != 0)
        {
            return false;
        }

        var dark = 1;
        NativeMethods.DwmSetWindowAttribute(
            handle,
            DwmwaUseImmersiveDarkMode,
            ref dark,
            Marshal.SizeOf<int>());

        var corner = DwmWindowCornerRound;
        NativeMethods.DwmSetWindowAttribute(
            handle,
            DwmwaWindowCornerPreference,
            ref corner,
            Marshal.SizeOf<int>());

        var backdrop = DwmSystemBackdropTransientWindow;
        return NativeMethods.DwmSetWindowAttribute(
            handle,
            DwmwaSystemBackdropType,
            ref backdrop,
            Marshal.SizeOf<int>()) == 0;
    }

    private static bool TryApplyAccentBlur(IntPtr handle)
    {
        var policy = new AccentPolicy
        {
            AccentState = AccentEnableAcrylicBlurBehind,
            AccentFlags = AccentFlagDrawAllBorders,
            GradientColor = AcrylicGradientColor,
        };

        var size = Marshal.SizeOf<AccentPolicy>();
        var dataPointer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(policy, dataPointer, false);
            var data = new WindowCompositionAttributeData
            {
                Attribute = WcaAccentPolicy,
                Data = dataPointer,
                SizeOfData = size,
            };
            return NativeMethods.SetWindowCompositionAttribute(handle, ref data);
        }
        finally
        {
            Marshal.FreeHGlobal(dataPointer);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public int GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    private static class NativeMethods
    {
        [DllImport("dwmapi.dll")]
        internal static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);

        [DllImport("dwmapi.dll")]
        internal static extern int DwmSetWindowAttribute(
            IntPtr hwnd,
            int attribute,
            ref int value,
            int size);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetWindowCompositionAttribute(
            IntPtr hwnd,
            ref WindowCompositionAttributeData data);
    }
}
