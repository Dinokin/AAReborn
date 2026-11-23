using Godot;
using AAReborn.Audio;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Ui.Campus;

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
        uint elapsedMilliseconds = (uint)Math.Min(milliseconds, uint.MaxValue);
        _musicMillisecondFraction = milliseconds - elapsedMilliseconds;
        var musicTiming = _musicTiming;
        var snapshot = MusicSnapshot();
        if (musicTiming.Tick(snapshot, elapsedMilliseconds) is { } request)
        {
            MusicRequested?.Invoke(request);
        }
    }

    internal CampusMusicSnapshot MusicSnapshot()
    {
        var social = GameSession.Instance.Social;
        var occupants = new List<CampusMusicOccupant>();
        foreach (int seat in _world.Locations.Keys)
        {
            if (_world.Location(seat) is not { } location)
            {
                continue;
            }

            var activity = _autonomy?.ReadAiActivity(seat) ?? CampusAiActivity.Initial;
            if (_conversation?.PartnerSeat == seat)
            {
                activity = activity with
                {
                    AiState = CampusMusicRules.ExecutingAiState,
                    ActionId = _conversation.ActiveActionId,
                };
            }

            if (ActiveFight?.Outcome is { } fight && (fight.InitiatorSeat == seat || fight.RecipientSeat == seat))
            {
                activity = activity with
                {
                    AiState = CampusMusicRules.ExecutingAiState,
                    ActionId = (int)CampusAction.Fight,
                };
            }

            global::System.Collections.Generic.List<global::AAReborn.Audio.CampusMusicOccupant> occupantSnapshots = occupants;
            int occupantSeat = seat;
            int occupantRoom = location.Room;
            int occupantMood = social.MoodAxis(seat);
            int occupantPopularityTier = social.PopularityTier(seat);
            int occupantAiState = activity.AiState;
            int occupantAction = activity.ActionId;
            bool encounterActive = activity.IsEncounterActive;
            int? occupantRelationshipAxisToPlayer = social.LeadingRelationshipAxis(seat, _details.PlayerSeat);
            global::AAReborn.Audio.CampusMusicOccupant occupantSnapshot = new(
                occupantSeat,
                occupantRoom,
                occupantMood,
                occupantPopularityTier,
                occupantAiState,
                occupantAction,
                IsEncounterActive: encounterActive,
                FirstRelationshipKindToPlayer:
                    occupantRelationshipAxisToPlayer);
            occupantSnapshots.Add(occupantSnapshot);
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
                AiState = CampusMusicRules.ExecutingAiState,
                ActionId = conversation.ActiveActionId,
            };
        }

        if (ActiveFight is not null)
        {
            playerActivity = playerActivity with
            {
                AiState = CampusMusicRules.ExecutingAiState,
                ActionId = (int)CampusAction.Fight,
            };
        }

        int playerSeat = _details.PlayerSeat;
        int playerRoom = _currentRoom;
        bool playerIsFemale = _player.Gender == FemaleMusicGender;

        return new(
            playerSeat,
            playerRoom,
            playerIsFemale,
            occupants)
        {
            PlayerAiState = playerActivity.AiState,
            PlayerAction = playerActivity.ActionId,
            PlayerAnimationLocked = _conversation is not null || _playerActivity,
            IsPlayerEncounterActive = playerActivity.IsEncounterActive,
            ForceMoodSix = CampusSocialRules.AdditionalFlag("everyone_in_mood"),
            CurrentTrack = playback.CurrentTrack,
            PendingTrack = playback.PendingTrack,
            IsPlaying = playback.IsPlaying,
            TransitionPending = playback.TransitionPending,
        };
    }
}
