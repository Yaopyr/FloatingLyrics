namespace FloatingLyrics.Core.Lyrics;

/// <summary>
/// Selects the enabled providers in configured order from the registered set.
/// This ticket only wires the enabled single source; concurrency, timeouts and
/// arbitration are handled by a later resolver ticket.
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
