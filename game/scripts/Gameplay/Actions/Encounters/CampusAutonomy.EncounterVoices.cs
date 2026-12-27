using AAReborn.Audio;
using AAReborn.Characters;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const int NoNpcEncounterVoiceSelector = -1;
    private const int NoNpcEncounterVoiceGroup = -1;
    private const int FirstInitialEncounterVoiceSelector = 15;
    private const int LastInitialEncounterVoiceSelector = 19;
    private const int FirstSharedEncounterVoiceSelector = 20;
    private const int LastSharedEncounterVoiceSelector = 22;
    private const int NativeEncounterVoiceSelector23 = 23;
    private const int NativeEncounterVoiceSelector24 = 24;
    private const int NativeEncounterVoiceSelector25 = 25;
    private static readonly string[][] NpcEncounterVoiceStems = [["h0_000_04_00", "h0_000_05_00", "h0_000_06_00"], ["h0_002_00_00", "h0_002_01_00", "h0_002_02_00"], ["h0_005_03_00", "h0_005_04_00", "h0_005_05_00"], ["h0_005_00_00", "h0_005_01_00", "h0_005_02_00"]];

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

        foreach (int speakerSeat in new[]
        {
            originalFirstSeat, originalSecondSeat
        })
        {
            RosterMember member = _class.Roster[speakerSeat];

            if (member.Gender != FemaleEncounterGender || (!changed && Clock < encounter.VoiceUntil.GetValueOrDefault(speakerSeat)))
                continue;

            if (encounter.PendingVoices.TryGetValue(speakerSeat, out CampusVoicePlayback? pending))
            {
                StartVoice(speakerSeat, pending);

                continue;
            }

            int group = selector switch
            {
                >= FirstInitialEncounterVoiceSelector and <= LastInitialEncounterVoiceSelector => speakerSeat == originalFirstSeat ? 0 : 1,
                >= FirstSharedEncounterVoiceSelector and <= LastSharedEncounterVoiceSelector or NativeEncounterVoiceSelector24 => 1,
                NativeEncounterVoiceSelector23 => speakerSeat == originalFirstSeat ? 0 : 2,
                NativeEncounterVoiceSelector25 => speakerSeat == originalFirstSeat ? 3 : 1,
                _ => NoNpcEncounterVoiceGroup
            };

            if (group < 0)
                continue;

            string[] stems = NpcEncounterVoiceStems[group];
            string stem = stems[_draw() % stems.Length];
            string suffix = "_" + stem;
            var voice = new CharacterVoiceClip(member.Personality, new CharacterVoiceAddress(suffix, CharacterVoiceSource.Suffix));

            if (_world.Location(speakerSeat) is not { } actor || _callbacks.PrepareSpeech?.Invoke(new CampusSpeechCue(speakerSeat, actor.Room, voice)) is not { } playback)
                continue;

            encounter.PendingVoices[speakerSeat] = playback;
            playback.IsPendingForOwner = IsPending;
            StartVoice(speakerSeat, playback);

            bool IsPending() => _npcEncounters.ContainsValue(encounter) && encounter.PendingVoices.GetValueOrDefault(speakerSeat) == playback;
        }

        void StartVoice(int speakerSeat, CampusVoicePlayback playback)
        {
            if (playback.Remaining(Clock) is not { } duration)
                return;

            encounter.PendingVoices.Remove(speakerSeat);
            encounter.VoiceUntil[speakerSeat] = Clock + duration;
        }
    }

    private void PlayNpcEncounterEndingLine(Routine routine)
    {
        PlayNextLine(routine);

        if (routine.Speech.Count == 0)
            routine.Until = Clock;
    }
}