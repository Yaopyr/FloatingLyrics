namespace FloatingLyrics.Core.Windows;

/// <summary>
/// Picks the NetEase Cloud Music executable from an already-read registry value
/// and a list of known install locations. All filesystem access is delegated to
/// the caller through <paramref name="fileExists"/> so this type stays IO-free.
/// </summary>
public static class NeteaseInstall
{
    public static string? Locate(
        string? registryPath,
        IReadOnlyList<string> fallbackPaths,
        Func<string, bool> fileExists)
    {
        if (!string.IsNullOrWhiteSpace(registryPath) && fileExists(registryPath))
        {
            return registryPath;
        }

        foreach (var path in fallbackPaths)
        {
            if (!string.IsNullOrWhiteSpace(path) && fileExists(path))
            {
                return path;
            }
        }

        return null;
    }
}
