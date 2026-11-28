using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using FloatingLyrics.Core.Placement;
using Brushes = System.Windows.Media.Brushes;

namespace FloatingLyrics.App.Overlay;

/// <summary>
/// Borderless topmost line window. It is transparent, never activates, is
/// click-through and stays out of Alt+Tab/taskbar.
/// </summary>
public sealed class LyricLineWindow : Window
{
    private const int GwlExStyle = -20;
    private const long WsExTransparent = 0x00000020;
    private const long WsExToolWindow = 0x00000080;
    private const long WsExLayered = 0x00080000;
    private const long WsExNoActivate = 0x08000000;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;

    private readonly double _padding;

    public LyricLineWindow(LyricLineVisual visual, double padding)
    {
        ArgumentNullException.ThrowIfNull(visual);

        _padding = Math.Max(0, padding);
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Manual;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        Left = -20000;
        Top = -20000;

        var width = visual.ContentSize.Width + _padding * 2;
        var height = visual.ContentSize.Height + _padding * 2;
        Width = width;
        Height = height;

        var root = new Canvas
        {
            Width = width,
            Height = height,
            Background = Brushes.Transparent,
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(visual, _padding);
        Canvas.SetTop(visual, _padding);
        root.Children.Add(visual);
        Content = root;

        SourceInitialized += OnSourceInitialized;
    }

    public void PlaceAt(PixelRect physicalRect)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        NativeMethods.SetWindowPos(
            handle,
            NativeMethods.HwndTopmost,
            (int)Math.Round(physicalRect.X),
            (int)Math.Round(physicalRect.Y),
            (int)Math.Round(physicalRect.Width),
            (int)Math.Round(physicalRect.Height),
            SwpNoActivate | SwpShowWindow);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var style = NativeMethods.GetWindowLongPtr(handle, GwlExStyle).ToInt64();
        style |= WsExTransparent | WsExToolWindow | WsExLayered | WsExNoActivate;
        NativeMethods.SetWindowLongPtr(handle, GwlExStyle, new IntPtr(style));
    }

    private static class NativeMethods
    {
        internal static readonly IntPtr HwndTopmost = new(-1);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        internal static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        internal static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll", EntryPoint = "SetWindowPos")]
        internal static extern bool SetWindowPos(
            IntPtr hWnd,
            IntPtr hWndInsertAfter,
            int x,
            int y,
            int cx,
            int cy,
            uint flags);
    }
}
