using AAReborn.AssetLoading;
using AAReborn.Audio;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Ui.Campus.Dialogue;
using Godot;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private Control? _groupDialogue;
    private AudioStreamPlayer? _groupVoice;
    private int _groupVoiceSpeakerSeat;
    private CampusVoicePlayback? _pendingGroupVoice;

    private double PlayPlayerGroupCall()
    {
        PlayPlayerGesture(CampusGesture.CallGroup);

        return _avatar?.GestureDuration(CampusGesture.CallGroup) ?? 0;
    }

    private void ClearPlayerGroupCall()
    {
        _avatar?.ClearGesture();
    }

    private CampusVoicePlayback PreparePlayerGroupLine(int speakerSeat, string? caption, CharacterVoiceClip? clip, int? aboutSeat = null)
    {
        return PrepareGroupVoice(speakerSeat, clip, voice => ShowPlayerGroupLine(speakerSeat, caption, voice, aboutSeat));
    }

    private CampusVoicePlayback PrepareGroupVoice(int speakerSeat, CharacterVoiceClip? clip, Func<AudioStream?, double> present)
    {
        ClearPlayerGroupLine();
        _groupVoiceSpeakerSeat = speakerSeat;
        Assets assets = Assets.Instance;
        int generation = assets.ClassCacheGeneration;
        RosterMember? speaker = _details.Roster.GetValueOrDefault(speakerSeat);
        Task<PreparedCharacterVoice> prepared = speaker is not null && clip is { } request ? CharacterVoice.PrepareClip(assets, request, VoicePreparation.Playback) : Task.FromResult(default(PreparedCharacterVoice));
        var playback = new CampusVoicePlayback(prepared, Start);
        _pendingGroupVoice = playback;

        return playback;

        double Start(CampusVoicePlayback playback, double elapsed)
        {
            if (_pendingGroupVoice != playback)
                return 0;

            _pendingGroupVoice = null;

            if (generation != assets.ClassCacheGeneration || speaker?.CharacterId != _details.Roster.GetValueOrDefault(speakerSeat)?.CharacterId)
                return 0;

            return present(prepared.Result.Stream);
        }
    }

    private double ShowPlayerGroupLine(int speakerSeat, string? caption, AudioStream? voice, int? aboutSeat)
    {
        if (!_details.Roster.TryGetValue(speakerSeat, out RosterMember? member))
            return 0;

        double duration = PlayGroupVoice(speakerSeat, member, voice);

        if (caption is null)
        {
            if (voice is not null && _groupVoice is { } player && _world.Location(speakerSeat) is { } speaker && speaker.Room == _currentRoom)
                ShowCampusSubtitle(speakerSeat, player, aboutSeat);

            return duration;
        }

        var panel = new Control
        {
            Name = "GroupDialogue",
            MouseFilter = MouseFilterEnum.Ignore
        };

        _groupDialogue = panel;
        AddChild(panel);
        panel.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        AddCaptionBand(panel);
        CampusConversation.AddSpeakerLabel(panel).Text = $"{member.Family} {member.Given}".Trim();
        CampusConversation.AddCaptionLabel(panel).Text = caption;

        return duration;
    }

    private double PlayGroupVoice(int speakerSeat, RosterMember member, AudioStream? voice)
    {
        if (voice is null)
            return 0;

        float pitch = CharacterVoice.PitchScale(member);
        _groupVoiceSpeakerSeat = speakerSeat;

        _groupVoice = new AudioStreamPlayer
        {
            Name = "GroupVoice",
            PitchScale = pitch,
            Stream = voice
        };

        AddChild(_groupVoice);
        RefreshGroupVoiceVolume();
        _groupVoice.Play();

        return voice.GetLength() / pitch;
    }

    private void RefreshGroupVoiceVolume()
    {
        if (_groupVoice is not null && _details.Roster.TryGetValue(_groupVoiceSpeakerSeat, out RosterMember? speaker))
            _groupVoice.VolumeDb = NpcVoiceVolume(speaker.Personality, false);
    }

    private void ClearPlayerGroupLine()
    {
        _pendingGroupVoice = null;
        _speechBubbles?.ClearInvitation();

        if (_groupVoice is { } voice)
        {
            _groupVoice = null;
            _speechBubbles?.Clear(voice);
            RemoveChild(voice);
            voice.QueueFree();
        }

        if (_groupDialogue is not { } panel)
            return;

        _groupDialogue = null;
        RemoveChild(panel);
        panel.QueueFree();
    }
}