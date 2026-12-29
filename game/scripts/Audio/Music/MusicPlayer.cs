using AAReborn.AssetLoading;
using AAReborn.Settings;
using Godot;

namespace AAReborn.Audio.Music;

internal sealed class MusicPlayer(AudioStreamPlayer player)
{
    private const int MillisecondsPerSecond = 1000;
    private readonly MusicTransition _transition = new();
    private double _millisecondFraction;
    private AudioStream? _queuedMusic;

    internal int CurrentTrack => _transition.CurrentTrack;
    internal int QueuedTrack => _transition.QueuedTrack;
    internal bool Playing => player.Playing;
    internal bool IsTransitioning => _transition.IsActive;

    private static bool CustomMusic => GameSettings.Instance?.GetValue("additional", "custom_bgm_enabled").AsBool() ?? false;

    internal static bool PrepareTrack(int trackId)
    {
        if (Assets.Instance.PreparingMusic)
            return false;

        Assets.Instance.PrepareMusic($"Bgm{trackId:00}.ogg", CustomMusic);

        return true;
    }

    private static AudioStream? LoadTrack(int trackId) => Assets.Instance.Music($"Bgm{trackId:00}.ogg", CustomMusic);

    internal void Play(int trackId)
    {
        Adopt(trackId);
        PlayTrack(LoadTrack(trackId));
    }

    internal void Stop()
    {
        player.Stop();
    }

    private void Adopt(int trackId)
    {
        _transition.Adopt(trackId);
        _queuedMusic = null;
        ApplyGain();
    }

    private void PlayTrack(AudioStream? track)
    {
        player.Stop();

        if (track is null)
            return;

        AudioStreamLoop.TryConfigure(track);
        player.Stream = track;
        player.Play();
    }

    internal void RefreshSources()
    {
        if (CurrentTrack >= 0 && player.Stream is not null)
            PlayTrack(LoadTrack(CurrentTrack));

        if (QueuedTrack >= 0)
            _queuedMusic = LoadTrack(QueuedTrack);
    }

    internal void Request(int trackId, uint fadeMilliseconds)
    {
        if (trackId < 0)
            return;

        AudioStream? track = LoadTrack(trackId);

        if (track is null)
            return;

        // 567490 directly restarts a stopped current track; zero here is a
        // direct-play request, not a zero-duration native fade (which stalls).
        if (fadeMilliseconds == 0)
        {
            Adopt(trackId);
            PlayTrack(track);
        }
        else if (_transition.Request(trackId, fadeMilliseconds, player.Playing))
        {
            _queuedMusic = track;
        }
    }

    internal void Update(double delta)
    {
        if (!double.IsFinite(delta) || delta < 0)
            return;

        double milliseconds = delta * MillisecondsPerSecond + _millisecondFraction;
        var elapsedMilliseconds = (uint)Math.Min(milliseconds, uint.MaxValue);
        _millisecondFraction = milliseconds - elapsedMilliseconds;

        if (!_transition.IsActive)
            return;

        int? switched = _transition.Update(elapsedMilliseconds);
        ApplyGain();

        if (switched is not null)
        {
            PlayTrack(_queuedMusic);
            _queuedMusic = null;
        }
    }

    internal void ApplyGain()
    {
        player.VolumeDb = GameSettings.Instance.ChannelVolumeDb("bgm", _transition.Gain);
    }
}