using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using FloatingLyrics.App.Infrastructure;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Cursors = System.Windows.Input.Cursors;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace FloatingLyrics.App.UI;

/// <summary>
/// Borderless acrylic popup menu shared by the tray icon and the taskbar
/// widget. It is topmost, closes on deactivate/Esc/outside click, and clamps
/// itself inside the work area of the monitor nearest to the requested anchor.
/// </summary>
public sealed partial class AcrylicMenuWindow : Window
{
    private const double RowHeight = 34;
    private const double RowCornerRadius = 6;
    private const double CheckmarkWidth = 18;

    private static readonly Brush TextBrush = CreateBrush(Color.FromRgb(0xF2, 0xF5, 0xF9));
    private static readonly Brush HoverBrush = CreateBrush(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF));
    private static readonly Brush SeparatorBrush = CreateBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));

    // The acrylic surface supplies most of the background; the tint only adds
    // enough darkness for text contrast. The near-opaque tint is reserved for
    // the fallback where no blur is available.
    private static readonly Brush AcrylicTintBrush = CreateBrush(Color.FromArgb(0x59, 0x1A, 0x1B, 0x20));
    private static readonly Brush FallbackTintBrush = CreateBrush(Color.FromArgb(0xE6, 0x1A, 0x1B, 0x20));

    private readonly IReadOnlyList<AppMenuItem> _items;
    private readonly List<Row> _rows = [];
    private readonly DispatcherTimer _outsideClickTimer;
    private int _highlighted = -1;
    private bool _leftButtonReleasedSinceShown;

    public AcrylicMenuWindow(IReadOnlyList<AppMenuItem> items)
    {
        _items = items ?? throw new ArgumentNullException(nameof(items));

        InitializeComponent();
        BuildRows();

        // The widget cannot activate its host surface, so SetForegroundWindow
        // may be refused and Deactivated never fires. Poll the cursor while the
        // menu is open and close on a left click outside its bounds.
        _outsideClickTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(120),
        };
        _outsideClickTimer.Tick += OnOutsideClickTick;

        SourceInitialized += OnSourceInitialized;
        Deactivated += OnDeactivated;
        PreviewKeyDown += OnPreviewKeyDown;
        Closed += (_, _) => StopOutsideClickWatch();
    }

    /// <summary>
    /// Shows the menu with its top-left corner at the given DIP coordinates,
    /// clamped into the monitor work area.
    /// </summary>
    public void ShowAt(double screenLeft, double screenTop)
    {
        if (!IsVisible)
        {
            // Measure off-screen first so the size-to-content height is known
            // before the final clamped position is applied.
            Left = -20000;
            Top = -20000;
            Show();
        }

        UpdateLayout();
        PositionAt(screenLeft, screenTop);
        Activate();

        // Ignore the click that opened the menu: require a release before a
        // held left button can be treated as an outside click.
        _leftButtonReleasedSinceShown = false;
        _outsideClickTimer.Start();
    }

    private void BuildRows()
    {
        foreach (var item in _items)
        {
            if (item.IsSeparator)
            {
                ItemsHost.Children.Add(new Border
                {
                    Height = 1,
                    Margin = new Thickness(8, 4, 8, 4),
                    Background = SeparatorBrush,
                });
                continue;
            }

            var rowIndex = _rows.Count;
            var checkmark = new TextBlock
            {
                Text = item.IsChecked ? "✓" : string.Empty,
                Foreground = TextBrush,
                Width = item.IsChecked ? CheckmarkWidth : 0,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
            };
            var label = new TextBlock
            {
                Text = item.Text,
                Foreground = TextBrush,
                Padding = new Thickness(12, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            var panel = new DockPanel();
            DockPanel.SetDock(checkmark, Dock.Left);
            panel.Children.Add(checkmark);
            panel.Children.Add(label);

            var row = new Border
            {
                Height = RowHeight,
                CornerRadius = new CornerRadius(RowCornerRadius),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                Child = panel,
            };

            row.MouseEnter += (_, _) => SetHighlighted(rowIndex);
            row.MouseLeave += (_, _) =>
            {
                if (_highlighted == rowIndex)
                {
                    SetHighlighted(-1);
                }
            };
            row.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                Invoke(item);
            };

            ItemsHost.Children.Add(row);
            _rows.Add(new Row(row, item));
        }
    }

    private void SetHighlighted(int index)
    {
        _highlighted = index;
        for (var i = 0; i < _rows.Count; i++)
        {
            _rows[i].Border.Background = i == index ? HoverBrush : Brushes.Transparent;
        }
    }

    private void MoveHighlight(int delta)
    {
        if (_rows.Count == 0)
        {
            return;
        }

        var next = _highlighted < 0
            ? (delta > 0 ? 0 : _rows.Count - 1)
            : (_highlighted + delta + _rows.Count) % _rows.Count;
        SetHighlighted(next);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                Close();
                break;
            case Key.Up:
                e.Handled = true;
                MoveHighlight(-1);
                break;
            case Key.Down:
                e.Handled = true;
                MoveHighlight(1);
                break;
            case Key.Enter:
                if (_highlighted >= 0 && _highlighted < _rows.Count)
                {
                    e.Handled = true;
                    Invoke(_rows[_highlighted].Item);
                }

                break;
        }
    }

    private void Invoke(AppMenuItem item)
    {
        if (!IsVisible)
        {
            return;
        }

        Close();
        item.Invoke?.Invoke();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var acrylic = AcrylicBackdrop.Apply(this);
        RootBorder.Background = acrylic ? AcrylicTintBrush : FallbackTintBrush;
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        StopOutsideClickWatch();
        if (IsVisible)
        {
            Close();
        }
    }

    private void OnOutsideClickTick(object? sender, EventArgs e)
    {
        if (!IsVisible)
        {
            StopOutsideClickWatch();
            return;
        }

        if ((NativeMethods.GetAsyncKeyState(NativeMethods.VkLeftButton) & 0x8000) == 0)
        {
            _leftButtonReleasedSinceShown = true;
            return;
        }

        if (!_leftButtonReleasedSinceShown)
        {
            return;
        }

        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero
            || !NativeMethods.GetWindowRect(handle, out var bounds)
            || !NativeMethods.GetCursorPos(out var cursor))
        {
            return;
        }

        if (cursor.X < bounds.Left || cursor.X >= bounds.Right
            || cursor.Y < bounds.Top || cursor.Y >= bounds.Bottom)
        {
            Close();
        }
    }

    private void StopOutsideClickWatch() => _outsideClickTimer.Stop();

    private void PositionAt(double leftDip, double topDip)
    {
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (scale <= 0)
        {
            scale = 1.0;
        }

        // Probe the monitor with the window's current DPI, then convert the
        // requested DIP anchor with that monitor's own scale so high-DPI
        // secondary monitors land where the caller asked.
        var probe = new NativePoint
        {
            X = (int)Math.Round(leftDip * scale),
            Y = (int)Math.Round(topDip * scale),
        };
        var monitor = NativeMethods.MonitorFromPoint(probe, NativeMethods.MonitorDefaultToNearest);
        var monitorScale = GetMonitorScale(monitor, scale);

        var width = Math.Max(1, (int)Math.Ceiling(ActualWidth * monitorScale));
        var height = Math.Max(1, (int)Math.Ceiling(ActualHeight * monitorScale));
        var x = (int)Math.Round(leftDip * monitorScale);
        var y = (int)Math.Round(topDip * monitorScale);

        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor != IntPtr.Zero && NativeMethods.GetMonitorInfo(monitor, ref info))
        {
            var work = info.WorkArea;
            x = Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - width));
            y = Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - height));
        }

        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            Left = leftDip;
            Top = topDip;
            return;
        }

        NativeMethods.SetWindowPos(
            handle,
            NativeMethods.HwndTopmost,
            x,
            y,
            0,
            0,
            NativeMethods.SwpNoSize | NativeMethods.SwpNoActivate | NativeMethods.SwpShowWindow);
    }

    private static double GetMonitorScale(IntPtr monitor, double fallback)
    {
        if (monitor != IntPtr.Zero
            && NativeMethods.GetDpiForMonitor(monitor, 0, out var dpiX, out _) == 0
            && dpiX > 0)
        {
            return dpiX / 96.0;
        }

        return fallback;
    }

    private static Brush CreateBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private sealed record Row(Border Border, AppMenuItem Item);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect WorkArea;
        public uint Flags;
    }

    private static class NativeMethods
    {
        internal const int MonitorDefaultToNearest = 2;
        internal const int VkLeftButton = 0x01;
        internal static readonly IntPtr HwndTopmost = new(-1);
        internal const uint SwpNoSize = 0x0001;
        internal const uint SwpNoActivate = 0x0010;
        internal const uint SwpShowWindow = 0x0040;

        [DllImport("user32.dll")]
        internal static extern IntPtr MonitorFromPoint(NativePoint point, int flags);

        [DllImport("user32.dll", EntryPoint = "GetWindowRect")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetCursorPos(out NativePoint point);

        [DllImport("user32.dll")]
        internal static extern short GetAsyncKeyState(int virtualKey);

        [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

        [DllImport("Shcore.dll")]
        internal static extern int GetDpiForMonitor(
            IntPtr monitor,
            int dpiType,
            out uint dpiX,
            out uint dpiY);

        [DllImport("user32.dll", EntryPoint = "SetWindowPos")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetWindowPos(
            IntPtr hwnd,
            IntPtr insertAfter,
            int x,
            int y,
            int width,
            int height,
            uint flags);
    }
}
