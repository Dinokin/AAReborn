using AAReborn.Audio;
using AAReborn.Audio.Encounter;
using AAReborn.Characters;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int NoNpcEncounterVoiceSelector = -1;

    private void PlayNpcEncounterVoices(NpcEncounterState encounter)
    {
        CampusEncounterRequest request = encounter.Session.Request;
        int originalFirstSeat = encounter.Session.InitiatorIsFirst ? request.InitiatorSeat : request.RecipientSeat;
        int originalSecondSeat = encounter.Session.InitiatorIsFirst ? request.RecipientSeat : request.InitiatorSeat;
        int selector = encounter.Style!.MotionVoiceSelector;
        bool changed = selector != encounter.VoiceSelector;
        encounter.VoiceSelector = selector;

        if (changed)
            encounter.PendingVoices.Clear();

        ReadOnlySpan<int> speakers =
        [
            originalFirstSeat,
            originalSecondSeat
        ];

        foreach (int speakerSeat in speakers)
        {
            RosterMember member = _class.Roster[speakerSeat];

            if (member.Gender != FemaleEncounterGender || (!changed && Clock < encounter.VoiceUntil.GetValueOrDefault(speakerSeat)))
                continue;

            if (encounter.PendingVoices.TryGetValue(speakerSeat, out CampusVoicePlayback? pending))
            {
                StartVoice(speakerSeat, pending);

                continue;
            }

            if (NpcEncounterVoices.SelectSuffix(selector, speakerSeat == originalFirstSeat, _draw) is not { } suffix)
                continue;

            var voice = new CharacterVoiceClip(member.Personality, new CharacterVoiceAddress(suffix, CharacterVoiceSource.Suffix));

            if (_world.Location(speakerSeat) is not { } actor || _callbacks.PrepareSpeech?.Invoke(new CampusSpeechCue(speakerSeat, actor.Room, voice)) is not { } playback)
                continue;

            TrackNpcEncounterVoice(encounter, speakerSeat, playback);
            StartVoice(speakerSeat, playback);
        }

        void StartVoice(int speakerSeat, CampusVoicePlayback playback)
        {
            if (playback.Remaining(Clock) is not { } duration)
                return;

            encounter.PendingVoices.Remove(speakerSeat);
            encounter.VoiceUntil[speakerSeat] = Clock + duration;
        }
    }

    private void TrackNpcEncounterVoice(NpcEncounterState encounter, int speakerSeat, CampusVoicePlayback playback)
    {
        encounter.PendingVoices[speakerSeat] = playback;
        playback.IsPendingForOwner = IsPending;

        bool IsPending() => _npcEncounters.ContainsValue(encounter) && encounter.PendingVoices.GetValueOrDefault(speakerSeat) == playback;
    }

    private void PlayNpcEncounterEndingLine(Routine routine)
    {
        PlayNextLine(routine);

        if (routine.Speech.Count == 0)
            routine.Until = Clock;
    }
}