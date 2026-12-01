namespace FloatingLyrics.Core.Playback;

public sealed class PlaybackClock
{
    private static readonly TimeSpan DriftCorrectionThreshold = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan SeekThreshold = TimeSpan.FromSeconds(1.5);

    private TimeSpan _duration;
    private TimeSpan _anchorPosition;
    private DateTimeOffset _anchorTime;
    private bool _hasAnchor;
    private bool _isPlaying;
    private bool _timelineEstablished;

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

        var hasTimeline = snapshot.Duration > TimeSpan.Zero || snapshot.Position > TimeSpan.Zero;
        if (!hasTimeline)
        {
            // SMTC reports no usable position or duration (e.g. NetEase Cloud Music
            // exposing 0/0). Free-run from the existing anchor by wall clock and never
            // let the meaningless sample position pull the clock back to zero.
            _timelineEstablished = false;

            if (snapshot.IsPlaying != _isPlaying)
            {
                _anchorPosition = GetPosition(now);
                _anchorTime = now;
                _hasAnchor = true;
            }

            _isPlaying = snapshot.IsPlaying;
            return false;
        }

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

        if (firstTimelineSample
            || !_hasAnchor
            || seek
            || snapshot.IsPlaying != _isPlaying
            || deviation > DriftCorrectionThreshold)
        {
            _anchorPosition = position;
            _anchorTime = now;
            _hasAnchor = true;
        }

        _timelineEstablished = true;
        _isPlaying = snapshot.IsPlaying;
        return seek;
    }

    public TimeSpan GetPosition(DateTimeOffset now)
    {
        if (!_hasAnchor)
        {
            return TimeSpan.Zero;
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

    private void ResetAnchor()
    {
        _anchorPosition = TimeSpan.Zero;
        _anchorTime = default;
        _hasAnchor = false;
        _isPlaying = false;
        _timelineEstablished = false;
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
