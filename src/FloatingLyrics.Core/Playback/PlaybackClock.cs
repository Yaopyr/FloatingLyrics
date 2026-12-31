namespace FloatingLyrics.Core.Playback;

public sealed class PlaybackClock
{
    // Asymmetric correction: a reported position ahead of the predicted clock is
    // pulled back quickly, but a position slightly behind is tolerated because
    // players commonly report rounded/stale positions. Making both directions
    // 250 ms re-anchored on every sample and produced a sawtooth slow-down.
    private static readonly TimeSpan ForwardCorrectionThreshold = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan BackwardCorrectionThreshold = TimeSpan.FromMilliseconds(600);
    private static readonly TimeSpan SeekThreshold = TimeSpan.FromSeconds(1.5);

    private TimeSpan _duration;
    private TimeSpan _anchorPosition;
    private DateTimeOffset _anchorTime;
    private bool _hasAnchor;
    private bool _isPlaying;
    private bool _timelineEstablished;
    private bool _frozen;

    public bool IsPlaying => _isPlaying;

    public void TrackSong(TimeSpan duration)
    {
        _duration = duration > TimeSpan.Zero ? duration : TimeSpan.Zero;
        ResetAnchor();
    }

    public bool Update(PlaybackSnapshot snapshot, DateTimeOffset now)
    {
        if (snapshot.Duration > TimeSpan.Zero)
        {
            _duration = snapshot.Duration;
        }

        switch (snapshot.Source)
        {
            case ClockSource.NoProgress:
                EnterNoProgress(snapshot, now);
                return false;
            case ClockSource.FreeRun:
                _frozen = false;
                UpdateFreeRun(snapshot, now);
                return false;
            default:
                _frozen = false;
                return UpdateTimeline(snapshot, now);
        }
    }

    public TimeSpan GetPosition(DateTimeOffset now)
    {
        if (!_hasAnchor)
        {
            return TimeSpan.Zero;
        }

        // Safe no-progress mode: hold the last known position and never advance
        // by wall clock, even while the SMTC session still reports playing.
        if (_frozen)
        {
            return Clamp(_anchorPosition);
        }

        var position = _anchorPosition;
        if (_isPlaying)
        {
            var elapsed = now - _anchorTime;
            if (elapsed > TimeSpan.Zero)
            {
                position += elapsed;
            }
        }

        return Clamp(position);
    }

    public void Reset()
    {
        _duration = TimeSpan.Zero;
        _isPlaying = false;
        ResetAnchor();
    }

    private void EnterNoProgress(PlaybackSnapshot snapshot, DateTimeOffset now)
    {
        // Freeze at the last known position (0s if no clock ever ran). No tick
        // advance, no extrapolation and no seek detection; IsPlaying still
        // follows SMTC so the music-reactive animation keeps responding.
        if (!_frozen)
        {
            _anchorPosition = GetPosition(now);
            _anchorTime = now;
            _hasAnchor = true;
        }

        _frozen = true;
        _timelineEstablished = false;
        _isPlaying = snapshot.IsPlaying;
    }

    private void UpdateFreeRun(PlaybackSnapshot snapshot, DateTimeOffset now)
    {
        // A missing timeline on a non-NetEase session keeps free-running from
        // its own anchor by wall clock; the meaningless sample position must
        // never pull the clock back to zero.
        _timelineEstablished = false;

        if (snapshot.IsPlaying != _isPlaying)
        {
            _anchorPosition = GetPosition(now);
            _anchorTime = now;
            _hasAnchor = true;
        }

        _isPlaying = snapshot.IsPlaying;
    }

    private bool UpdateTimeline(PlaybackSnapshot snapshot, DateTimeOffset now)
    {
        var position = Clamp(snapshot.Position);
        var pauseTransition = _isPlaying && !snapshot.IsPlaying;

        // On a playing-to-paused transition the extrapolated position overshoots by the
        // sample latency, so compare against the last anchor instead. Any real jump
        // larger than the seek threshold still counts as a seek.
        var reference = pauseTransition ? Clamp(_anchorPosition) : GetPosition(now);
        var deviation = (position - reference).Duration();

        // The first usable sample after free-running is a fresh reference point, not a
        // seek, however far it is from the wall-clock estimate.
        var firstTimelineSample = !_timelineEstablished;
        var seek = !firstTimelineSample
            && _hasAnchor
            && position > TimeSpan.Zero
            && deviation > SeekThreshold;

        // Correct only when the reported position is meaningfully ahead
        // (forward) or far enough behind (backward); the seek check above still
        // uses the absolute deviation.
        var driftCorrection = position - reference > ForwardCorrectionThreshold
            || reference - position > BackwardCorrectionThreshold;

        if (firstTimelineSample
            || !_hasAnchor
            || seek
            || snapshot.IsPlaying != _isPlaying
            || driftCorrection)
        {
            _anchorPosition = position;
            _anchorTime = now;
            _hasAnchor = true;
        }

        _timelineEstablished = true;
        _isPlaying = snapshot.IsPlaying;
        return seek;
    }

    private void ResetAnchor()
    {
        _anchorPosition = TimeSpan.Zero;
        _anchorTime = default;
        _hasAnchor = false;
        _isPlaying = false;
        _timelineEstablished = false;
        _frozen = false;
    }

    private TimeSpan Clamp(TimeSpan position)
    {
        if (position < TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        if (_duration > TimeSpan.Zero && position > _duration)
        {
            return _duration;
        }

        return position;
    }
}
