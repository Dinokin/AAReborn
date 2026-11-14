using Godot;

public partial class Title
{
    private const uint EncounterMusicFadeMilliseconds = 300;
    private const int MillisecondsPerSecond = 1000;
    private const int MusicIdOffset = 3;
    private const int MusicIdWidth = 2;
    private const int MinimumMusicNameLength = 5;
    private readonly NativeMusicTransition _musicTransition = new();
    private AudioStream? _queuedMusic;
    private float _musicGain = 1;
    private double _musicMillisecondFraction;

    private void PlayMusic(string name)
    {
        global::NativeMusicTransition receiverMusicTransition = _musicTransition;
        int computedTrack = MusicId(name);
        receiverMusicTransition.Adopt(computedTrack);
        _queuedMusic = null;
        ApplyMusicGain(1);
        global::Godot.AudioStream? computedTrack2 = Assets.Instance.Music(name);
        PlayMusicTrack(computedTrack2);
    }

    private void PlayMusicTrack(AudioStream? track)
    {
        _music.Stop();
        if (track is null)
        {
            return;
        }

        if (track is AudioStreamOggVorbis vorbis)
        {
            vorbis.Loop = true;
        }
        else if (track is AudioStreamWav wav)
        {
            wav.LoopMode = AudioStreamWav.LoopModeEnum.Forward;
            double sampleCount = wav.GetLength() * wav.MixRate;
            wav.LoopEnd = (int)Math.Round(sampleCount);
        }
        _music.Stream = track;
        _music.Play();
    }

    private void RefreshMusicSources()
    {
        if (_musicTransition.CurrentTrack >= 0 && _music.Stream is not null)
        {
            string name = $"Bgm{_musicTransition.CurrentTrack:00}.ogg";
            var track = Assets.Instance.Music(name);
            PlayMusicTrack(track);
        }

        if (_musicTransition.QueuedTrack >= 0)
        {
            string name = $"Bgm{_musicTransition.QueuedTrack:00}.ogg";
            _queuedMusic = Assets.Instance.Music(name);
        }
    }

    private CampusMusicPlayback MusicPlayback()
    {
        return new(
            _musicTransition.CurrentTrack,
            _musicTransition.QueuedTrack,
            _music.Playing,
            _musicTransition.IsActive);
    }

    private void RequestCampusMusic(CampusMusicRequest request)
    {
        if (_campus is { } campus && (campus.Visible || campus.HasActiveEncounter) && campus.CanProcess())
        {
            RequestMusic(request.TrackId, request.FadeMilliseconds);
        }
    }

    private void FadeEncounterMusic(string name)
    {
        int computedTrackId = MusicId(name);
        RequestMusic(computedTrackId, EncounterMusicFadeMilliseconds);
    }

    private void RequestMusic(int trackId, uint fadeMilliseconds)
    {
        if (trackId < 0)
        {
            return;
        }

        string fileName = $"Bgm{trackId:00}.ogg";
        AudioStream? track = Assets.Instance.Music(fileName);
        if (track is null)
        {
            return;
        }
        // 567490 directly restarts a stopped current track; zero here is a
        // direct-play request, not a zero-duration native fade (which stalls).
        if (fadeMilliseconds == 0)
        {
            _musicTransition.Adopt(trackId);
            _queuedMusic = null;
            ApplyMusicGain(1);
            PlayMusicTrack(track);
        }
        else if (_musicTransition.Request(trackId, fadeMilliseconds, _music.Playing))
        {
            _queuedMusic = track;
        }
    }

    private void TickMusic(double delta)
    {
        if (_music is null || !double.IsFinite(delta) || delta < 0)
        {
            return;
        }

        double milliseconds = delta * MillisecondsPerSecond + _musicMillisecondFraction;
        uint elapsed = (uint)Math.Min(milliseconds, uint.MaxValue);
        _musicMillisecondFraction = milliseconds - elapsed;
        if (!_musicTransition.IsActive)
        {
            return;
        }

        int? switched = _musicTransition.Update(elapsed);
        ApplyMusicGain(_musicTransition.Gain);
        if (switched is not null)
        {
            PlayMusicTrack(_queuedMusic);
            _queuedMusic = null;
        }
    }

    private void ApplyMusicGain(float gain)
    {
        _musicGain = gain;
        _music.VolumeDb = GameSettings.Instance.ChannelVolumeDb("bgm", gain);
    }

    private static int MusicId(string name)
    {
        if (!name.StartsWith("Bgm", StringComparison.OrdinalIgnoreCase) || name.Length < MinimumMusicNameLength)
        {
            return -1;
        }

        var digits = name.AsSpan(MusicIdOffset, MusicIdWidth);

        return int.TryParse(digits, out int id) ? id : -1;
    }
}
