using AAReborn.AssetLoading;
using AAReborn.Audio;
using AAReborn.Gameplay.Campus;
using AAReborn.Settings;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private CampusVoiceCueCheckpoint[] _restoredVoices = [];

    internal CampusPresentationCheckpoint CaptureVisibleState()
    {
        var voices = new List<CampusVoiceCueCheckpoint>();
        var restoredSeats = new HashSet<int>();
        foreach (var (seat, voice) in _npcVoices)
        {
            if (!voice.Player.Playing || voice.Player.Stream is not { } stream)
                continue;

            float offset = voice.Player.GetPlaybackPosition();
            if (offset >= stream.GetLength())
                continue;

            voices.Add(new(voice.Cue, voice.Background, offset));
            restoredSeats.Add(seat);
        }

        return new(
            _musicTiming.CaptureCheckpoint(),
            _population.CaptureCheckpoint(),
            _avatar?.CaptureCheckpoint(),
            new(_selectedRoomSeat, _roomSelectionIndex, _hud.CaptureCheckpoint()))
        {
            Voices = voices.ToArray(),
            Captions = _speechBubbles?.CaptureStandalone(restoredSeats) ?? []
        };
    }

    internal void RestoreVisibleState(CampusPresentationCheckpoint checkpoint)
    {
        _musicTiming.RestoreCheckpoint(checkpoint.Ambience);
        _population.RestoreCheckpoint(checkpoint.Population);
        if (checkpoint.Player is { } player)
            _avatar?.RestoreCheckpoint(player);

        var selection = checkpoint.Selection;
        _selectedRoomSeat = selection.Seat;
        _roomSelectionIndex = selection.Index;
        if (selection.Hud.TargetShown && selection.Seat is { } selected && _details.Roster.ContainsKey(selected))
            ShowTarget(selected);

        _hud.RestoreCheckpoint(selection.Hud);
        UpdateClassmateRing();
        _restoredVoices = checkpoint.Voices;
        if (GameSettings.Instance.SubtitlesEnabled)
            _speechBubbles?.RestoreStandalone(checkpoint.Captions);
    }

    internal void ResumeRestoredPresentation()
    {
        foreach (var voice in _restoredVoices)
        {
            var cue = voice.Cue;
            if (VoiceSpeakerRoom(cue.SpeakerSeat) != cue.Room || CharacterVoice.LoadClip(Assets.Instance, cue.Clip) is not { } stream ||
                voice.Offset >= stream.GetLength())
            {
                continue;
            }

            PlayNpcLine(cue, stream, voice.Background, voice.Offset);
        }

        _restoredVoices = [];
        RefreshRestoredMusic();
    }
}
