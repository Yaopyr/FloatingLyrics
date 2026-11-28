using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace FloatingLyrics.App.Infrastructure;

/// <summary>
/// Applies the Windows acrylic material to a borderless WPF window. Windows 11
/// 22H2+ uses the DWM system backdrop with rounded corners and immersive dark
/// mode; older builds fall back to the accent blur policy with an extended
/// glass frame. When every API is unavailable the caller keeps the dark tint
/// supplied by its content so the window stays readable.
/// </summary>
public static class AcrylicBackdrop
{
    private const int MinSystemBackdropBuild = 22621;
    private const int MinWin11Build = 22000;
    private const double CornerRadiusDip = 12;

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

    private static readonly ConditionalWeakTable<Window, object> RoundedWindows = new();
    private static bool _systemBackdropLogged;
    private static bool _accentLogged;
    private static bool _failureLogged;

    /// <summary>
    /// Call after the window source exists (typically from
    /// <c>SourceInitialized</c>). Returns true when a real acrylic blur was
    /// applied; false means the caller should keep its near-opaque dark tint.
    /// </summary>
    public static bool Apply(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        var build = Environment.OSVersion.Version.Build;

        try
        {
            if (build >= MinSystemBackdropBuild && TryApplySystemBackdrop(handle))
            {
                LogOnce(ref _systemBackdropLogged, "Acrylic backdrop applied through the DWM system backdrop.");
                return true;
            }

            // Win10 fallback (and Win11 builds where the system backdrop is
            // unavailable): extend the DWM glass frame first, otherwise the
            // transparent WPF pixels composite as opaque black and the accent
            // blur never shows through.
            TryExtendFrameIntoClientArea(handle);
            var blurred = TryApplyAccentBlur(handle);

            if (build < MinWin11Build)
            {
                // Win10 ignores DWMWA_WINDOW_CORNER_PREFERENCE, so clip the
                // HWND itself; otherwise the square window corners reveal the
                // glass behind the rounded content border.
                ApplyRoundedWindowRegion(window);
            }
            else
            {
                TryApplyRoundCorners(handle);
            }

            if (blurred)
            {
                LogOnce(ref _accentLogged, "Acrylic backdrop applied through the accent blur fallback.");
                return true;
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            AppLog.Warn($"Acrylic backdrop API unavailable: {ex.Message}");
        }

        if (!_failureLogged)
        {
            _failureLogged = true;
            AppLog.Warn("Acrylic backdrop unavailable; keeping the dark content tint.");
        }

        return false;    }

    private static bool TryApplySystemBackdrop(IntPtr handle)
    {
        if (!TryExtendFrameIntoClientArea(handle))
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

    private static bool TryExtendFrameIntoClientArea(IntPtr handle)
    {
        var margins = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        return NativeMethods.DwmExtendFrameIntoClientArea(handle, ref margins) == 0;
    }

    private static void TryApplyRoundCorners(IntPtr handle)
    {
        var corner = DwmWindowCornerRound;
        NativeMethods.DwmSetWindowAttribute(
            handle,
            DwmwaWindowCornerPreference,
            ref corner,
            Marshal.SizeOf<int>());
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

    private static void ApplyRoundedWindowRegion(Window window)
    {
        if (!RoundedWindows.TryAdd(window, new object()))
        {
            return;
        }

        window.SizeChanged += (_, _) => UpdateWindowRegion(window);
        window.DpiChanged += (_, _) => UpdateWindowRegion(window);
        UpdateWindowRegion(window);
    }

    private static void UpdateWindowRegion(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var scale = VisualTreeHelper.GetDpi(window).DpiScaleX;
        if (scale <= 0)
        {
            scale = 1.0;
        }

        var width = (int)Math.Ceiling(window.ActualWidth * scale);
        var height = (int)Math.Ceiling(window.ActualHeight * scale);
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var diameter = Math.Max(2, (int)Math.Round(CornerRadiusDip * scale * 2));
        var region = NativeMethods.CreateRoundRectRgn(0, 0, width + 1, height + 1, diameter, diameter);
        if (region == IntPtr.Zero)
        {
            return;
        }

        // The window owns the region after a successful nonzero return.
        if (NativeMethods.SetWindowRgn(handle, region, true) == 0)
        {
            NativeMethods.DeleteObject(region);
        }
    }

    private static void LogOnce(ref bool logged, string message)
    {
        if (logged)
        {
            return;
        }

        logged = true;
        AppLog.Info(message);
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

        [DllImport("gdi32.dll")]
        internal static extern IntPtr CreateRoundRectRgn(
            int left,
            int top,
            int right,
            int bottom,
            int widthEllipse,
            int heightEllipse);

        [DllImport("user32.dll")]
        internal static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, bool redraw);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool DeleteObject(IntPtr handle);
    }
}
