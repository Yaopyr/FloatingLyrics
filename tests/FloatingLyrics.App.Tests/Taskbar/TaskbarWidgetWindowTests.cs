using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using FloatingLyrics.App.Taskbar;
using FloatingLyrics.App.Tests.Settings;
using FloatingLyrics.Core.Playback;

namespace FloatingLyrics.App.Tests.Taskbar;

/// <summary>
/// The taskbar widget no longer draws or computes playback progress: the pill
/// keeps only the cover and the previous / play-pause / next transport buttons.
/// These tests pin the public seams: the window's visual tree,
/// <see cref="TaskbarWidgetWindow.Apply"/>, the <see cref="TaskbarWidgetState"/>
/// shape, and the controller's clock wiring.
/// </summary>
public class TaskbarWidgetWindowTests
{
    private const string PlayGlyph = "\uE768";
    private const string PauseGlyph = "\uE769";

    [StaFact]
    public void VisualTree_HasNoProgressTrackOrFill() => WpfTestHost.Run(() =>
    {
        var window = new TaskbarWidgetWindow();
        try
        {
            window.UpdateLayout();
            Assert.Null(FindNamed(window, "ProgressTrack"));
            Assert.Null(FindNamed(window, "ProgressFill"));
        }
        finally
        {
            window.Close();
        }
    });

    [StaFact]
    public void ApplyNull_DisablesControls_AndHasNoProgress() => WpfTestHost.Run(() =>
    {
        var window = new TaskbarWidgetWindow();
        try
        {
            window.Apply(null);
            window.UpdateLayout();

            Assert.Equal(0.4, window.RootBorder.Opacity, 6);
            Assert.False(window.PreviousButton.IsEnabled);
            Assert.False(window.PlayPauseButton.IsEnabled);
            Assert.False(window.NextButton.IsEnabled);
            Assert.Equal(PlayGlyph, window.PlayPauseGlyph.Text);
            Assert.Equal(Visibility.Collapsed, window.CoverImage.Visibility);
            Assert.Null(FindNamed(window, "ProgressTrack"));
            Assert.Null(FindNamed(window, "ProgressFill"));
        }
        finally
        {
            window.Close();
        }
    });

    [StaFact]
    public void ApplyState_EnablesControlsAndShowsGlyph_HasNoProgress() => WpfTestHost.Run(() =>
    {
        var window = new TaskbarWidgetWindow();
        try
        {
            var state = new TaskbarWidgetState(
                IsPlaying: true,
                CanSkipPrevious: true,
                CanTogglePlayPause: true,
                CanSkipNext: true,
                Cover: null);
            window.Apply(state);
            window.UpdateLayout();

            Assert.Equal(1.0, window.RootBorder.Opacity, 6);
            Assert.True(window.PreviousButton.IsEnabled);
            Assert.True(window.PlayPauseButton.IsEnabled);
            Assert.True(window.NextButton.IsEnabled);
            Assert.Equal(PauseGlyph, window.PlayPauseGlyph.Text);
            Assert.Null(FindNamed(window, "ProgressTrack"));
            Assert.Null(FindNamed(window, "ProgressFill"));
        }
        finally
        {
            window.Close();
        }
    });

    [StaFact]
    public void TransportButtons_RaiseControlEvents() => WpfTestHost.Run(() =>
    {
        var window = new TaskbarWidgetWindow();
        try
        {
            var previous = false;
            var playPause = false;
            var next = false;
            window.PreviousRequested += (_, _) => previous = true;
            window.PlayPauseRequested += (_, _) => playPause = true;
            window.NextRequested += (_, _) => next = true;

            window.PreviousButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.PlayPauseButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.NextButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            Assert.True(previous);
            Assert.True(playPause);
            Assert.True(next);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void State_ExposesNoPositionDurationOrProgressMembers()
    {
        var type = typeof(TaskbarWidgetState);
        Assert.Null(type.GetProperty("Position"));
        Assert.Null(type.GetProperty("Duration"));
        Assert.Null(type.GetProperty("HasProgress"));
        Assert.Null(type.GetProperty("Title"));
        Assert.Null(type.GetProperty("Artist"));

        var parameters = type.GetConstructors().Single().GetParameters();
        Assert.DoesNotContain(parameters, p => p.Name is "Position" or "Duration" or "HasProgress" or "Title" or "Artist");
    }

    [Fact]
    public void Controller_DoesNotHoldAPlaybackClock()
    {
        var fields = typeof(TaskbarWidgetController).GetFields(
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.DoesNotContain(fields, f => f.FieldType == typeof(PlaybackClock));
    }

    private static FrameworkElement? FindNamed(Window window, string name) =>
        window.FindName(name) as FrameworkElement;
}
