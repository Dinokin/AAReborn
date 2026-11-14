using Godot;

internal readonly record struct CampusMusicPlayback(
    int CurrentTrack,
    int PendingTrack,
    bool IsPlaying,
    bool TransitionPending);

public partial class CampusScreen
{
    private readonly CampusMusicTiming _musicTiming = new(CampusSocialState.Draw);
    private double _musicMillisecondFraction;

    internal event Action<CampusMusicRequest>? MusicRequested;
    internal Func<CampusMusicPlayback>? ReadMusicPlayback
    {
        get; set;
    }

    internal void RefreshMusic()
    {
        UpdateCampusMusic(0);
    }

    private void UpdateCampusMusic(double delta)
    {
        if (!RoomAvailable || _goingHome || !IsVisibleInTree() || !CanProcess())
        {
            return;
        }

        if (!double.IsFinite(delta) || delta < 0)
        {
            return;
        }

        double milliseconds = delta * 1000 + _musicMillisecondFraction;
        uint elapsed = (uint)Math.Min(milliseconds, uint.MaxValue);
        _musicMillisecondFraction = milliseconds - elapsed;
        if (_musicTiming.Tick(MusicSnapshot(), elapsed) is { } request)
        {
            MusicRequested?.Invoke(request);
        }
    }

    internal CampusMusicSnapshot MusicSnapshot()
    {
        var social = ClassSaves.Instance.Social;
        var occupants = new List<CampusMusicOccupant>();
        foreach (int seat in _population.Seats)
        {
            if (!_population.TryGetLocation(seat, out var location))
            {
                continue;
            }

            var activity = _autonomy?.MusicActivity(seat) ?? default;
            if (_conversation?.PartnerSeat == seat)
            {
                activity = (7, _conversation.ActiveAction);
            }

            if (_fight is { } fight && (fight.InitiatorSeat == seat || fight.RecipientSeat == seat))
            {
                activity = (7, 34);
            }

            occupants.Add(new(
                seat,
                location.Room,
                social.Mood(seat),
                social.SocialRank(seat),
                activity.Stage,
                activity.Action,
                FirstRelationshipKindToPlayer:
                    social.LeadingRelationshipAxis(seat, _details.PlayerSeat)));
        }
        var playback = ReadMusicPlayback?.Invoke() ?? new CampusMusicPlayback(
            7,
            -1,
            false,
            false);
        var playerActivity = _autonomy?.MusicActivity(_details.PlayerSeat) ?? default;
        if (_conversation is { } conversation)
        {
            playerActivity = (7, conversation.ActiveAction);
        }

        if (_fight is not null)
        {
            playerActivity = (7, 34);
        }

        return new(
            _details.PlayerSeat,
            _currentRoom,
            _player.Gender == 1,
            occupants)
        {
            PlayerActionStage = playerActivity.Stage,
            PlayerAction = playerActivity.Action,
            PlayerAnimationLocked = _conversation is not null || _playerActivity,
            ForceMoodSix = CampusSocialRules.AdditionalFlag("everyone_in_mood"),
            CurrentTrack = playback.CurrentTrack,
            PendingTrack = playback.PendingTrack,
            IsPlaying = playback.IsPlaying,
            TransitionPending = playback.TransitionPending,
        };
    }
}
