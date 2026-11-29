namespace FloatingLyrics.Core.Netease;

public static class NeteaseSessionFilter
{
    private static readonly string[] Markers = ["cloudmusic", "netease", "网易云", "orpheus"];

    public static bool IsNetease(string? appUserModelId)
    {
        if (string.IsNullOrWhiteSpace(appUserModelId))
        {
            return false;
        }

        foreach (var marker in Markers)
        {
            if (appUserModelId.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
