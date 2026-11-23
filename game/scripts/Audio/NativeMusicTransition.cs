namespace AAReborn.Audio;

// AA2Play 0x4F09F0/0x4F0A20/0x4F0B90, with campus request guards from 0x567370.
// The gain is the native slot multiplier; apply it through ChannelVolumeDb.
internal sealed class NativeMusicTransition
{
    private const uint DefaultDurationMilliseconds = 300;
    private const int NoTrack = -1;

    private uint _elapsedMs;
    private uint _durationMs;

    internal NativeMusicTransition(int initialTrack = NoTrack)
    {
        CurrentTrack = initialTrack;
    }

    internal int CurrentTrack
    {
        get; private set;
    }
    internal int QueuedTrack
    {
        get;
        private set;
    } = NoTrack;
    internal float Gain
    {
        get;
        private set;
    } = 1;
    internal bool IsActive
    {
        get; private set;
    }
    internal bool IsFadingIn
    {
        get; private set;
    }

    // Resolve the asset before requesting it. Same-current/queued requests do not
    // interrupt an existing fade. A stopped track can restart only while idle.
    internal bool Request(int trackId, uint durationMs = DefaultDurationMilliseconds, bool isPlaying = true)
    {
        if ((trackId == CurrentTrack || trackId == QueuedTrack) && (isPlaying || IsActive))
        {
            return false;
        }

        QueuedTrack = trackId;
        _durationMs = durationMs;
        _elapsedMs = 0;
        IsFadingIn = false;
        IsActive = true;

        return true;
    }

    // Returns a track to switch at silence, at most once per request. As in the
    // original, a long frame never consumes both legs: overshoot is discarded.
    internal int? Update(uint deltaMs)
    {
        if (!IsActive)
        {
            return null;
        }

        _elapsedMs = unchecked(_elapsedMs + deltaMs);
        double progress = 0;
        if (_durationMs != 0)
        {
            double fraction = (double)_elapsedMs / _durationMs;
            progress = Math.Clamp(fraction, 0, 1);
        }
        Gain = (float)(IsFadingIn ? progress : 1 - progress);
        if (!IsFadingIn && Gain == 0)
        {
            _elapsedMs = 0;
            IsFadingIn = true;
            CurrentTrack = QueuedTrack;
            QueuedTrack = NoTrack;

            return CurrentTrack;
        }
        if (IsFadingIn && Gain == 1)
        {
            IsActive = false;
        }

        return null;
    }

    internal void Cancel()
    {
        QueuedTrack = NoTrack;
        _durationMs = 0;
        _elapsedMs = 0;
        IsFadingIn = false;
        IsActive = false;
        Gain = 1;
    }

    // Immediate music changes (menus or another owner) abandon the campus fade.
    internal void Adopt(int trackId)
    {
        Cancel();
        CurrentTrack = trackId;
    }
}
