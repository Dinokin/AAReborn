using AAReborn.AssetLoading;
using AAReborn.Audio;
using AAReborn.Characters;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Campus;
using AAReborn.Settings;
using Godot;

namespace AAReborn.Ui.Campus;

public partial class CampusScreen
{
    private const float VolumePercentScale = 100f;
    private const float OverheardVoiceGain = 0.95f;
    private readonly Dictionary<int, NpcVoice> _npcVoices = [];
    private readonly Dictionary<int, WeakReference<CampusVoicePlayback>> _pendingNpcVoices = [];
    private int VoiceListenerRoom => _worldEncounter?.EncounterRoom ?? _conversation?.InitialReply?.Encounter?.EncounterRoom ?? _currentRoom;

    private CampusVoicePlayback? PrepareOverheardVoice(CampusSpeechCue cue)
    {
        if (!_details.Roster.TryGetValue(cue.SpeakerSeat, out RosterMember? speaker))
            return null;

        if (cue.Room == VoiceListenerRoom && VoiceSpeakerRoom(cue.SpeakerSeat) == cue.Room)
            return PrepareNpcVoice(cue, speaker, true);

        Task<PreparedCharacterVoice> duration = CharacterVoice.PrepareClip(Assets.Instance, cue.Clip, VoicePreparation.Duration);
        float pitch = CharacterVoice.PitchScale(speaker);

        return new CampusVoicePlayback(duration, Remaining);

        double Remaining(CampusVoicePlayback playback, double elapsed) => Math.Max(0, (duration.Result.Duration ?? 0) / pitch - elapsed);
    }

    private CampusVoicePlayback? PlayPublicVoiceCue(int speakerSeat, int speakerRoom, CharacterVoiceClip clip)
    {
        if (speakerRoom != VoiceListenerRoom || VoiceSpeakerRoom(speakerSeat) != speakerRoom || !_details.Roster.TryGetValue(speakerSeat, out RosterMember? member))
            return null;

        if (_npcVoices.TryGetValue(speakerSeat, out NpcVoice? voice) && voice.Player.Playing)
            return PlayingVoice(voice.Player);

        if (_groupVoiceSpeakerSeat == speakerSeat && _groupVoice is { Playing: true } groupVoice)
            return PlayingVoice(groupVoice);

        if (_pendingNpcVoices.TryGetValue(speakerSeat, out WeakReference<CampusVoicePlayback>? slot) && slot.TryGetTarget(out CampusVoicePlayback? pending) && pending.IsPendingForOwner?.Invoke() != false)
            return pending;

        if (_groupVoiceSpeakerSeat == speakerSeat && _pendingGroupVoice is { } group && group.IsPendingForOwner?.Invoke() != false)
            return group;

        return PrepareNpcVoice(new CampusSpeechCue(speakerSeat, speakerRoom, clip), member, false);

        static CampusVoicePlayback PlayingVoice(AudioStreamPlayer player)
        {
            return new CampusVoicePlayback(Task.CompletedTask, Remaining);

            double Remaining(CampusVoicePlayback playback, double elapsed) => Math.Max(0, player.Stream.GetLength() - player.GetPlaybackPosition()) / player.PitchScale;
        }
    }

    private CampusVoicePlayback PrepareNpcVoice(CampusSpeechCue cue, RosterMember speaker, bool background)
    {
        Assets assets = Assets.Instance;
        int generation = assets.ClassCacheGeneration;
        Task<PreparedCharacterVoice> prepared = CharacterVoice.PrepareClip(assets, cue.Clip, VoicePreparation.Playback);
        var playback = new CampusVoicePlayback(prepared, Start);
        _pendingNpcVoices[cue.SpeakerSeat] = new WeakReference<CampusVoicePlayback>(playback);

        return playback;

        double Start(CampusVoicePlayback playback, double elapsed)
        {
            PreparedCharacterVoice voice = prepared.Result;
            bool current = _pendingNpcVoices.TryGetValue(cue.SpeakerSeat, out WeakReference<CampusVoicePlayback>? slot) && slot.TryGetTarget(out CampusVoicePlayback? pending) && pending == playback;

            if (current)
                _pendingNpcVoices.Remove(cue.SpeakerSeat);

            if (current && generation == assets.ClassCacheGeneration && cue.Room == VoiceListenerRoom && VoiceSpeakerRoom(cue.SpeakerSeat) == cue.Room && _details.Roster.GetValueOrDefault(cue.SpeakerSeat)?.CharacterId == speaker.CharacterId && voice.Stream is { } stream)
                return PlayNpcLine(cue, stream, background);

            return background ? Math.Max(0, (voice.Duration ?? 0) / CharacterVoice.PitchScale(speaker) - elapsed) : 0;
        }
    }

    private int? VoiceSpeakerRoom(int seat) => seat == _details.PlayerSeat ? _world.PlayerLocation.Room : _world.Location(seat)?.Room;

    private double PlayNpcLine(CampusSpeechCue cue, AudioStream stream, bool background, float offset = 0)
    {
        if (cue.Room != VoiceListenerRoom || !_details.Roster.TryGetValue(cue.SpeakerSeat, out RosterMember? speaker))
            return 0;

        if (!_npcVoices.TryGetValue(cue.SpeakerSeat, out NpcVoice? voice))
        {
            var player = new AudioStreamPlayer
            {
                Name = $"NpcVoice{cue.SpeakerSeat:D2}"
            };

            voice = new NpcVoice(player);
            player.Finished += ReleaseStream;
            _npcVoices.Add(cue.SpeakerSeat, voice);
            AddChild(player);

            void ReleaseStream()
            {
                if (!player.Playing)
                    player.Stream = null;
            }
        }

        voice.Cue = cue;
        voice.Background = background;
        voice.Player.VolumeDb = NpcVoiceVolume(speaker.Personality, background);
        voice.Player.PitchScale = CharacterVoice.PitchScale(speaker);
        voice.Player.Stream = stream;
        voice.Player.Play(offset);

        ShowCampusSubtitle(cue.SpeakerSeat, voice.Player, cue.AboutSeat, new SubtitleSubstitutions
        {
            InitiatorItem = cue.ExchangeItemNames?.InitiatorItem,
            RecipientItem = cue.ExchangeItemNames?.RecipientItem,
            MeetingRoomName = cue.MeetingRoom is { } meetingRoom ? CampusRoomNames.Format(meetingRoom) : null
        });

        return (stream.GetLength() - offset) / voice.Player.PitchScale;
    }

    private static float NpcVoiceVolume(int personality, bool background)
    {
        GameSettings settings = GameSettings.Instance;
        float gain = settings.PersonalityVoiceGain(personality);

        // 4E1610 uses full voice gain; Listen applies to overheard conversations.
        if (background)
            gain *= settings.GetValue("additional", "background_voices_enabled").AsBool() ? OverheardVoiceGain * settings.GetValue("additional", "background_voice_volume").AsSingle() / VolumePercentScale : 0f;

        return settings.ChannelVolumeDb("voice", gain);
    }

    private void ApplyVoiceSettings(string group, string key)
    {
        if (group == "additional" && key == GameSettings.SubtitlesEnabledKey && !GameSettings.Instance.SubtitlesEnabled)
            _speechBubbles?.Clear();

        if (group != "sound" && (group != "additional" || key is not ("background_voices_enabled" or "background_voice_volume")))
            return;

        foreach ((int seat, NpcVoice voice) in _npcVoices)
        {
            if (voice.Player.Playing && (group == "sound" || voice.Background) && _details.Roster.TryGetValue(seat, out RosterMember? speaker))
                voice.Player.VolumeDb = NpcVoiceVolume(speaker.Personality, voice.Background);
        }

        if (group == "sound")
            RefreshGroupVoiceVolume();
    }

    private void DisconnectVoiceSettings()
    {
        GameSettings.Instance.ValueChanged -= ApplyVoiceSettings;

        if (_world is not null)
            _world.ActorMoved -= StopDepartedVoice;

        _pendingNpcVoices.Clear();
        _pendingGroupVoice = null;
    }

    private void StopDepartedVoice(int seat, CampusActorLocation location, bool changedRoom)
    {
        if (!changedRoom)
            return;

        if (location.Room != VoiceListenerRoom)
            StopNpcLine(seat);

        if (_groupVoiceSpeakerSeat == seat && _pendingGroupVoice is not null)
            _pendingGroupVoice = null;
    }

    private void StopNpcLine(int speakerSeat)
    {
        _pendingNpcVoices.Remove(speakerSeat);

        if (_npcVoices.TryGetValue(speakerSeat, out NpcVoice? voice))
        {
            voice.Player.Stop();
            voice.Player.Stream = null;
            _speechBubbles?.Clear(voice.Player);
        }
    }

    private void StopNpcVoice()
    {
        _pendingNpcVoices.Clear();
        _pendingGroupVoice = null;

        foreach (NpcVoice voice in _npcVoices.Values)
        {
            voice.Player.Stop();
            voice.Player.Stream = null;
        }

        _speechBubbles?.Clear();
    }

    private sealed record NpcVoice(AudioStreamPlayer Player)
    {
        internal CampusSpeechCue Cue { get; set; }

        internal bool Background { get; set; }
    }
}