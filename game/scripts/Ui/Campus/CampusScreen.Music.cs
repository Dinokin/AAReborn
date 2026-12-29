using AAReborn.Audio.Music;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private readonly CampusMusicTiming _musicTiming = new();
    private int? _preparedTrack;
    internal Func<CampusMusicPlayback>? ReadMusicPlayback { get; set; }

    internal event Action<CampusMusicRequest>? MusicRequested;

    internal void RefreshMusic()
    {
        UpdateCampusMusic(0);
    }

    private void RefreshRestoredMusic()
    {
        CampusAmbienceObservation observed = ObserveAmbience();
        CampusMusicSnapshot restored = CampusMusicTiming.Observe(_world, GameSession.Instance.Social, observed);

        if (CampusMusicTiming.ResolveRestoredTrack(restored) is { } request)
            MusicRequested?.Invoke(request);
    }

    private void UpdateCampusMusic(double delta)
    {
        if (!RoomAvailable || _goingHome || (!IsVisibleInTree() && !HasActiveEncounter) || !CanProcess())
            return;

        if (_musicTiming.Tick(_world, GameSession.Instance.Social, ObserveAmbience(), delta) is { } request)
        {
            MusicRequested?.Invoke(request);
        }
        else if (_musicTiming.UpcomingTrack is { } track)
        {
            if (_preparedTrack != track && MusicPlayer.PrepareTrack(track))
                _preparedTrack = track;

            return;
        }

        _preparedTrack = null;
    }

    private CampusAmbienceObservation ObserveAmbience() => new(_details.PlayerSeat, _currentRoom, _player.Gender)
    {
        ConversationPartner = _conversation?.PartnerSeat,
        ConversationAction = _conversation?.ActiveActionId,
        FightOutcome = ActiveFight?.Outcome,
        FightActive = ActiveFight is not null,
        PlayerBusy = _simulation.PlayerBusy,
        IsRenderedEncounterForced = _worldEncounter is { ModuleRoute: not null } encounter && encounter.GetForcedParticipants(_details.PlayerSeat).Any,
        ReadPlayback = ReadMusicPlayback
    };
}