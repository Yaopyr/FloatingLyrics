using FloatingLyrics.App.Overlay.Rendering;
using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Tests.Overlay;

/// <summary>
/// Locks down the reduced-motion dust policy: dust particles only play when the
/// chosen exit is dust and system animations are on.
/// </summary>
public class DustPolicyTests
{
    [Fact]
    public void ShouldPlayDust_DustWithMotion_Plays()
    {
        Assert.True(DustPolicy.ShouldPlayDust(ExitEffect.Dust, reducedMotion: false));
    }

    [Fact]
    public void ShouldPlayDust_DustWithReducedMotion_Skips()
    {
        Assert.False(DustPolicy.ShouldPlayDust(ExitEffect.Dust, reducedMotion: true));
    }

    [Fact]
    public void ShouldPlayDust_OtherEffect_NeverPlays()
    {
        Assert.False(DustPolicy.ShouldPlayDust(ExitEffect.Scatter, reducedMotion: false));
    }
}
