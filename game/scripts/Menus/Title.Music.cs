using Godot;

public partial class Title
{
    private readonly NativeMusicTransition _musicTransition = new();
    private AudioStream? _queuedMusic;
    private float _musicGain = 1;
    private double _musicMillisecondFraction;

    private void PlayMusic(string name)
    {
        _musicTransition.Adopt(MusicId(name));
        _queuedMusic = null;
        ApplyMusicGain(1);
        PlayMusicTrack(Assets.Instance.Music(name));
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
            wav.LoopEnd = (int)Math.Round(wav.GetLength() * wav.MixRate);
        }
        _music.Stream = track;
        _music.Play();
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
        if (_campus is { Visible: true } campus && campus.CanProcess())
        {
            RequestMusic(request.TrackId, request.FadeMilliseconds);
        }
    }

    private void FadeEncounterMusic(string name)
    {
        RequestMusic(MusicId(name), 300);
    }

    private void RequestMusic(int trackId, uint fadeMilliseconds)
    {
        if (trackId < 0 || Assets.Instance.Music($"Bgm{trackId:00}.ogg") is not { } track)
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

        double milliseconds = delta * 1000 + _musicMillisecondFraction;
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
        return name.StartsWith("Bgm", StringComparison.OrdinalIgnoreCase) &&
        name.Length >= 5 && int.TryParse(name.AsSpan(3, 2), out int id) ? id : -1;
    }
}
