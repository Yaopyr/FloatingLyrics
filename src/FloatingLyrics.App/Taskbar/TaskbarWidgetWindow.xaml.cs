using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using FloatingLyrics.App.Infrastructure;
using FloatingLyrics.Core.Placement;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;

namespace FloatingLyrics.App.Taskbar;

/// <summary>
/// Borderless, non-activating now-playing pill hosted above the shell taskbar.
/// It never takes focus or enters Alt+Tab, applies the same acrylic material as
/// the shared menu, and is positioned exclusively through <see cref="PlaceAt"/>
/// so the physical pixel rectangle from <c>TaskbarLayout</c> is authoritative.
/// </summary>
public partial class TaskbarWidgetWindow : Window
{
    private const string PlayGlyph = "\uE768";
    private const string PauseGlyph = "\uE769";

    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x00000080;
    private const long WsExNoActivate = 0x08000000;

    private const int WmMouseActivate = 0x0021;
    private const int MaNoActivate = 3;

    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;

    private static readonly IntPtr HwndTopmost = new(-1);

    private static readonly Brush AcrylicTintBrush = CreateBrush(Color.FromArgb(0x80, 0x1A, 0x1B, 0x20));
    private static readonly Brush FallbackTintBrush = CreateBrush(Color.FromArgb(0xE6, 0x1A, 0x1B, 0x20));

    private double _progressRatio;

    public TaskbarWidgetWindow()
    {
        InitializeComponent();

        SourceInitialized += OnSourceInitialized;
        RootBorder.MouseRightButtonUp += OnRootRightButtonUp;
        CoverHost.MouseLeftButtonUp += OnCoverClick;
        ProgressTrack.SizeChanged += (_, _) => UpdateProgressWidth();
    }

    public event EventHandler? CoverActivated;

    public event EventHandler? PreviousRequested;

    public event EventHandler? PlayPauseRequested;

    public event EventHandler? NextRequested;

    public event EventHandler? MenuRequested;

    /// <summary>
    /// Updates cover, transport state and the read-only progress line. A null
    /// state means there is no playback session: the pill dims to 40% and every
    /// transport button is disabled.
    /// </summary>
    public void Apply(TaskbarWidgetState? state)
    {
        if (state is null)
        {
            RootBorder.Opacity = 0.4;
            PreviousButton.IsEnabled = false;
            PlayPauseButton.IsEnabled = false;
            NextButton.IsEnabled = false;
            PlayPauseGlyph.Text = PlayGlyph;
            CoverImage.Source = null;
            CoverImage.Visibility = Visibility.Collapsed;
            ProgressTrack.Visibility = Visibility.Collapsed;
            _progressRatio = 0;
            ProgressFill.Width = 0;
            return;
        }

        RootBorder.Opacity = 1;
        PreviousButton.IsEnabled = state.CanSkipPrevious;
        PlayPauseButton.IsEnabled = state.CanTogglePlayPause;
        NextButton.IsEnabled = state.CanSkipNext;
        PlayPauseGlyph.Text = state.IsPlaying ? PauseGlyph : PlayGlyph;

        if (state.Cover is not null)
        {
            CoverImage.Source = state.Cover;
            CoverImage.Visibility = Visibility.Visible;
        }
        else
        {
            CoverImage.Source = null;
            CoverImage.Visibility = Visibility.Collapsed;
        }

        if (state.Duration > TimeSpan.Zero)
        {
            var ratio = state.Position.TotalMilliseconds / state.Duration.TotalMilliseconds;
            _progressRatio = double.IsFinite(ratio) ? Math.Clamp(ratio, 0, 1) : 0;
            ProgressTrack.Visibility = Visibility.Visible;
            UpdateProgressWidth();
        }
        else
        {
            _progressRatio = 0;
            ProgressFill.Width = 0;
            ProgressTrack.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>
    /// Moves and sizes the window in physical pixels and reasserts topmost
    /// without activating it.
    /// </summary>
    public void PlaceAt(PixelRect physicalRect)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        NativeMethods.SetWindowPos(
            handle,
            HwndTopmost,
            (int)Math.Round(physicalRect.X),
            (int)Math.Round(physicalRect.Y),
            (int)Math.Round(physicalRect.Width),
            (int)Math.Round(physicalRect.Height),
            SwpNoActivate | SwpShowWindow);
    }

    private void UpdateProgressWidth()
    {
        var trackWidth = ProgressTrack.ActualWidth;
        ProgressFill.Width = trackWidth > 0 ? trackWidth * _progressRatio : 0;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var style = NativeMethods.GetWindowLongPtr(handle, GwlExStyle).ToInt64();
        style |= WsExToolWindow | WsExNoActivate;
        NativeMethods.SetWindowLongPtr(handle, GwlExStyle, new IntPtr(style));

        HwndSource.FromHwnd(handle)?.AddHook(WndProc);

        var acrylic = AcrylicBackdrop.Apply(this);
        RootBorder.Background = acrylic ? AcrylicTintBrush : FallbackTintBrush;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmMouseActivate)
        {
            handled = true;
            return new IntPtr(MaNoActivate);
        }

        return IntPtr.Zero;
    }

    private void OnRootRightButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        e.Handled = true;
        MenuRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnCoverClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        e.Handled = true;
        CoverActivated?.Invoke(this, EventArgs.Empty);
    }

    private void OnPreviousClick(object sender, RoutedEventArgs e) =>
        PreviousRequested?.Invoke(this, EventArgs.Empty);

    private void OnPlayPauseClick(object sender, RoutedEventArgs e) =>
        PlayPauseRequested?.Invoke(this, EventArgs.Empty);

    private void OnNextClick(object sender, RoutedEventArgs e) =>
        NextRequested?.Invoke(this, EventArgs.Empty);

    private static Brush CreateBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static class NativeMethods
    {
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        internal static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        internal static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll", EntryPoint = "SetWindowPos")]
        [return: MarshalAs(UnmanagedType.Bool)]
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
