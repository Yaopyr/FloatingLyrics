namespace FloatingLyrics.Core.Lyrics;

/// <summary>
/// Turns a monotonically increasing song position into line and unit events.
/// Holds no timers and performs no rendering; callers drive it with the
/// position produced by the playback clock.
/// </summary>
public sealed class LyricScheduler
{
    private readonly List<int> _visibleLines = new();
    private readonly Dictionary<int, HashSet<int>> _shownUnits = new();
    private LyricDocument? _document;
    private int _maxVisibleLines = 1;

    public IReadOnlyList<int> VisibleLineIndices => _visibleLines;

    public int LineIndexAt(TimeSpan position) =>
        _document is null ? -1 : FindCurrentLine(position);

    public void Load(LyricDocument document, int maxVisibleLines)
    {
        _document = document;
        _maxVisibleLines = Math.Max(1, maxVisibleLines);
        ResetState();
    }

    public IReadOnlyList<LyricEvent> Tick(TimeSpan position)
    {
        if (_document is null)
        {
            return Array.Empty<LyricEvent>();
        }

        var events = new List<LyricEvent>();
        var current = FindCurrentLine(position);
        if (current >= 0 && !_visibleLines.Contains(current))
        {
            _visibleLines.Add(current);

            while (_visibleLines.Count > _maxVisibleLines)
            {
                var evicted = _visibleLines[0];
                _visibleLines.RemoveAt(0);
                _shownUnits.Remove(evicted);
                events.Add(new LyricEvent(LyricEventKind.LineHidden, evicted, -1, false));
            }

            _shownUnits[current] = new HashSet<int>();
            events.Add(new LyricEvent(LyricEventKind.LineShown, current, -1, true));
        }

        foreach (var lineIndex in _visibleLines)
        {
            AppendDueUnits(lineIndex, position, animate: true, events);
        }

        return events;
    }

    public IReadOnlyList<LyricEvent> Seek(TimeSpan position)
    {
        ResetState();

        var events = new List<LyricEvent>
        {
            new(LyricEventKind.Reset, -1, -1, false),
        };

        if (_document is null)
        {
            return events;
        }

        var current = FindCurrentLine(position);
        if (current < 0)
        {
            return events;
        }

        _visibleLines.Add(current);
        _shownUnits[current] = new HashSet<int>();
        events.Add(new LyricEvent(LyricEventKind.LineShown, current, -1, false));
        AppendDueUnits(current, position, animate: false, events);

        return events;
    }

    public IReadOnlyList<LyricEvent> Clear()
    {
        ResetState();
        return new[] { new LyricEvent(LyricEventKind.Reset, -1, -1, false) };
    }

    private void AppendDueUnits(int lineIndex, TimeSpan position, bool animate, List<LyricEvent> events)
    {
        var units = _document!.Lines[lineIndex].Units;
        if (!_shownUnits.TryGetValue(lineIndex, out var shown))
        {
            shown = new HashSet<int>();
            _shownUnits[lineIndex] = shown;
        }

        for (var unitIndex = 0; unitIndex < units.Count; unitIndex++)
        {
            if (units[unitIndex].AppearAt <= position && shown.Add(unitIndex))
            {
                events.Add(new LyricEvent(LyricEventKind.UnitShown, lineIndex, unitIndex, animate));
            }
        }
    }

    private int FindCurrentLine(TimeSpan position)
    {
        var lines = _document!.Lines;
        var low = 0;
        var high = lines.Count - 1;
        var result = -1;

        while (low <= high)
        {
            var mid = low + ((high - low) / 2);
            if (lines[mid].Start <= position)
            {
                result = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        return result;
    }

    private void ResetState()
    {
        _visibleLines.Clear();
        _shownUnits.Clear();
    }
}
