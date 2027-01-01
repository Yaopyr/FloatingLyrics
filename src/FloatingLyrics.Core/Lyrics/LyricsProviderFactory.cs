namespace FloatingLyrics.Core.Lyrics;

/// <summary>
/// Filters the registered providers down to the enabled ones, keeping the
/// configured order and de-duplicating by provider. Concurrency, timeouts and
/// arbitration are the responsibility of <see cref="LyricsResolver"/>.
/// </summary>
public static class LyricsProviderFactory
{
    public static IReadOnlyList<ILyricsProvider> Select(
        IEnumerable<ILyricsProvider> registered,
        IReadOnlyList<string> enabledIds)
    {
        ArgumentNullException.ThrowIfNull(registered);
        ArgumentNullException.ThrowIfNull(enabledIds);

        var byId = registered.ToDictionary(
            provider => provider.Id,
            StringComparer.OrdinalIgnoreCase);

        var selected = new List<ILyricsProvider>();
        foreach (var id in enabledIds)
        {
            if (byId.TryGetValue(id, out var provider) && !selected.Contains(provider))
            {
                selected.Add(provider);
            }
        }

        return selected;
    }
}
