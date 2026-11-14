using Godot;

internal readonly record struct CampusMusicPlayback(
    int CurrentTrack,
    int PendingTrack,
    bool IsPlaying,
    bool TransitionPending);

public partial class CampusScreen
{
    private const int MusicMillisecondsPerSecond = 1000;
    private const int FemaleMusicGender = 1;
    private readonly CampusMusicTiming _musicTiming = new(
        CampusSocialState.Draw);
    private CampusSocialState? _ambienceSocial;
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

    private int ReadAmbienceCategory()
    {
        return _musicTiming.Category;
    }

    private void UpdateCampusMusic(double delta)
    {
        if (!RoomAvailable || _goingHome || !IsVisibleInTree() && !HasActiveEncounter || !CanProcess())
        {
            return;
        }

        if (!double.IsFinite(delta) || delta < 0)
        {
            return;
        }

        double milliseconds = delta * MusicMillisecondsPerSecond + _musicMillisecondFraction;
        uint elapsed = (uint)Math.Min(milliseconds, uint.MaxValue);
        _musicMillisecondFraction = milliseconds - elapsed;
        var musicTiming = _musicTiming;
        var snapshot = MusicSnapshot();
        if (musicTiming.Tick(snapshot, elapsed) is { } request)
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

            var activity = _autonomy?.ReadAiActivity(seat) ?? CampusAiActivity.Initial;
            if (_conversation?.PartnerSeat == seat)
            {
                activity = activity with
                {
                    State = CampusMusicRules.ExecutingStage,
                    Action = _conversation.ActiveAction,
                };
            }

            if (_fight is { } fight && (fight.InitiatorSeat == seat || fight.RecipientSeat == seat))
            {
                activity = activity with
                {
                    State = CampusMusicRules.ExecutingStage,
                    Action = (int)CampusAction.Fight,
                };
            }

            global::System.Collections.Generic.List<global::CampusMusicOccupant> receiverOccupants = occupants;
            int computedSeat12 = seat;
            int computedRoom6 = location.Room;
            int computedMood2 = social.Mood(seat);
            int computedRank = social.SocialRank(seat);
            int computedActionStage = activity.State;
            int computedAction8 = activity.Action;
            bool computedNativeF79 = activity.F79;
            int? computedFirstRelationshipKindToPlayer = social.LeadingRelationshipAxis(seat, _details.PlayerSeat);
            global::CampusMusicOccupant computedItem = new(
                computedSeat12,
                computedRoom6,
                computedMood2,
                computedRank,
                computedActionStage,
                computedAction8,
                NativeF79: computedNativeF79,
                FirstRelationshipKindToPlayer:
                    computedFirstRelationshipKindToPlayer);
            receiverOccupants.Add(computedItem);
        }
        var playback = ReadMusicPlayback?.Invoke() ?? new CampusMusicPlayback(
            CampusMusicRules.DefaultTrack,
            CampusMusicRules.NoTrack,
            false,
            false);
        var playerActivity = _autonomy?.ReadAiActivity(_details.PlayerSeat) ?? CampusAiActivity.Initial;
        if (_conversation is { } conversation)
        {
            playerActivity = playerActivity with
            {
                State = CampusMusicRules.ExecutingStage,
                Action = conversation.ActiveAction,
            };
        }

        if (_fight is not null)
        {
            playerActivity = playerActivity with
            {
                State = CampusMusicRules.ExecutingStage,
                Action = (int)CampusAction.Fight,
            };
        }

        int computedPlayerSeat = _details.PlayerSeat;
        int computedPlayerRoom = _currentRoom;
        bool computedPlayerFemale = _player.Gender == FemaleMusicGender;

        return new(
            computedPlayerSeat,
            computedPlayerRoom,
            computedPlayerFemale,
            occupants)
        {
            PlayerActionStage = playerActivity.State,
            PlayerAction = playerActivity.Action,
            PlayerAnimationLocked = _conversation is not null || _playerActivity,
            PlayerNativeF79 = playerActivity.F79,
            ForceMoodSix = CampusSocialRules.AdditionalFlag("everyone_in_mood"),
            CurrentTrack = playback.CurrentTrack,
            PendingTrack = playback.PendingTrack,
            IsPlaying = playback.IsPlaying,
            TransitionPending = playback.TransitionPending,
        };
    }
}
