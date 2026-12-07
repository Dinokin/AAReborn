using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private readonly CampusMusicTiming _musicTiming = new();

    internal event Action<CampusMusicRequest>? MusicRequested;
    internal Func<CampusMusicPlayback>? ReadMusicPlayback { get; set; }

    internal void RefreshMusic()
    {
        UpdateCampusMusic(0);
    }

    private void RefreshRestoredMusic()
    {
        var observed = ObserveAmbience();
        var restored = CampusMusicTiming.Observe(_world, GameSession.Instance.Social, observed);
        if (CampusMusicTiming.ResolveRestoredTrack(restored) is { } request)
            MusicRequested?.Invoke(request);
    }

    private void UpdateCampusMusic(double delta)
    {
        if (!RoomAvailable || _goingHome || !IsVisibleInTree() && !HasActiveEncounter || !CanProcess())
            return;

        if (_musicTiming.Tick(_world, GameSession.Instance.Social, ObserveAmbience(), delta) is { } request)
            MusicRequested?.Invoke(request);
    }

    private CampusAmbienceObservation ObserveAmbience()
    {
        return new(_details.PlayerSeat, _currentRoom, _player.Gender)
        {
            ConversationPartner = _conversation?.PartnerSeat,
            ConversationAction = _conversation?.ActiveActionId,
            FightOutcome = ActiveFight?.Outcome,
            FightActive = ActiveFight is not null,
            PlayerBusy = _playerActivity,
            IsRenderedEncounterForced = _worldEncounter is { ModuleRoute: not null } encounter && encounter.GetForcedParticipants(_details.PlayerSeat).Any,
            ReadPlayback = ReadMusicPlayback
        };
    }
}
