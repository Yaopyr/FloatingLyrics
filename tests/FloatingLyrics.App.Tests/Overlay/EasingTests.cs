using System.Windows.Media.Animation;
using FloatingLyrics.App.Overlay.Rendering;

namespace FloatingLyrics.App.Tests.Overlay;

public class EasingTests
{
    private static readonly double[] Samples = { 0, 0.13, 0.37, 0.5, 0.81, 1 };

    [Fact]
    public void QuadraticOut_MatchesWpfQuadraticEase()
    {
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };

        foreach (var t in Samples)
        {
            Assert.Equal(ease.Ease(t), WpfEasing.QuadraticOut(t), 9);
        }
    }

    [Fact]
    public void CubicOut_MatchesWpfCubicEase()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        foreach (var t in Samples)
        {
            Assert.Equal(ease.Ease(t), WpfEasing.CubicOut(t), 9);
        }
    }

    [Fact]
    public void BackOut_MatchesWpfBackEase()
    {
        const double amplitude = 0.45;
        var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = amplitude };

        foreach (var t in Samples)
        {
            Assert.Equal(ease.Ease(t), WpfEasing.BackOut(t, amplitude), 9);
        }
    }

    [Fact]
    public void Endpoints_AreExact()
    {
        Assert.Equal(0, WpfEasing.QuadraticOut(0));
        Assert.Equal(1, WpfEasing.QuadraticOut(1));
        Assert.Equal(0, WpfEasing.CubicOut(0));
        Assert.Equal(1, WpfEasing.CubicOut(1));
        Assert.Equal(0, WpfEasing.BackOut(0, 0.45));
        Assert.Equal(1, WpfEasing.BackOut(1, 0.45));
    }
}
