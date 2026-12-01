using FloatingLyrics.Core.Config;

namespace FloatingLyrics.App.Overlay.Rendering;

/// <summary>
/// Pure policy for the dust exit: particles only play when the chosen exit is
/// dust and the system animation preference allows motion.
/// </summary>
public static class DustPolicy
{
    public static bool ShouldPlayDust(ExitEffect effect, bool reducedMotion) =>
        effect == ExitEffect.Dust && !reducedMotion;
}
