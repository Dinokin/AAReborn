using AAReborn.Audio.Music;
using AAReborn.Gameplay;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Scenes;

public partial class GameRoot
{
    private const int TitleMusic = 11;
    private const int SundayBedroomMusic = 13;
    private const uint EncounterMusicFadeMilliseconds = 300;
    private MusicPlayer _music = null!;

    private void PlayBedroomMusic()
    {
        _music.Play(GameSession.Instance.Weekday == DayOfWeek.Sunday ? SundayBedroomMusic : TitleMusic);
    }

    private void RequestEncounterMusic(CampusEncounterRequest request, int playerSeat)
    {
        int encounterTrack = request.GetForcedParticipants(playerSeat).Any ? CampusMusicRules.PlayerForceTrack : CampusMusicRules.PlayerEncounterTrack;
        _music.Request(encounterTrack, EncounterMusicFadeMilliseconds);
    }

    private CampusMusicPlayback MusicPlayback() => new(_music.CurrentTrack, _music.QueuedTrack, _music.Playing, _music.IsTransitioning);

    private void RequestCampusMusic(CampusMusicRequest request)
    {
        if (_campus is { } campus && (campus.Visible || campus.HasActiveEncounter) && campus.CanProcess())
            _music.Request(request.TrackId, request.FadeMilliseconds);
    }
}