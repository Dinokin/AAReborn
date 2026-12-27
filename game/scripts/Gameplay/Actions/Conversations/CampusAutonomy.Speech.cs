using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private const double ConversationEndDelay = 1;
    private readonly CampusLowTalk _lowTalk;
    private readonly List<CampusVoicePlayback> _publicVoices = [];

    internal event Action<int>? SpeechStopped;

    private void PlayPublicVoiceCue(int speakerSeat, int room, CampusLowTalk.PublicVoiceCue cue)
    {
        if (_callbacks.PlayPublicVoice is { } play && CampusLowTalk.PublicVoice(_class.Roster[speakerSeat].Personality, cue, _callbacks.ReadMember) is { } voice && play(speakerSeat, room, voice) is { } playback && !playback.Remaining(Clock).HasValue && !_publicVoices.Contains(playback))
            _publicVoices.Add(playback);
    }

    private void QueuePublicSpeech(Routine routine, CampusSocialOutcome outcome)
    {
        foreach (CampusSpeechLine line in _lowTalk.Select(outcome, _class, _social))
            routine.Speech.Enqueue(line);
    }

    private bool TryStartTimedSpeech(Routine routine, CampusSpeechLine line)
    {
        PendingRoutineVoice? pending = routine.PendingVoice;

        if (pending is null || pending.Line != line || pending.Variant != routine.VoiceVariant)
        {
            routine.PendingVoice = null;
            int room = _world.Location(line.SpeakerSeat)?.Room ?? NoRoutineRoom;

            var cue = new CampusSpeechCue(line.SpeakerSeat, room, line.Voice(routine.VoiceVariant), line.AboutSeat)
            {
                ExchangeItemNames = line.ExchangeItemNames,
                MeetingRoom = routine.Plan.Action == (int)CampusAction.MeetLater ? (CampusRoom?)routine.Plan.OrderRoom : null
            };

            if (_callbacks.PrepareSpeech?.Invoke(cue) is { } playback)
            {
                routine.PendingVoice = new PendingRoutineVoice(line, routine.VoiceVariant, playback);
                playback.IsPendingForOwner = IsPending;

                bool IsPending() => _routines.GetValueOrDefault(routine.Seat) == routine && routine.PendingVoice?.Playback == playback;
            }
        }

        double? duration = routine.PendingVoice is { } waiting ? waiting.Playback.Remaining(Clock) : 0;

        if (!duration.HasValue)
        {
            routine.Until = Clock;

            return true;
        }

        routine.PendingVoice = null;
        routine.VoiceVariant++;

        if (duration.Value <= 0)
            return false;

        routine.Until = Clock + duration.Value;

        return true;
    }

    private void PlayNextLine(Routine routine)
    {
        bool phaseCompleted = routine.Speech.Count == 0;
        var playing = false;

        while (routine.Speech.TryPeek(out CampusSpeechLine line))
        {
            if (TryStartTimedSpeech(routine, line))
            {
                playing = true;

                break;
            }

            routine.Speech.Dequeue();
            routine.VoiceVariant = 0;
            phaseCompleted = true;
        }

        if (phaseCompleted && routine.RefusalGesture)
        {
            //43EBE0 advances the next voice phase before43EC40 consumes the selector.
            routine.RefusalGesture = false;

            if (routine.PendingVoice is { } pending)
                pending.Playback.WhenStarted(StartRefusalGesture);
            else
                StartRefusalGesture();
        }

        if (!playing)
            routine.Until = Clock + ConversationEndDelay;

        void StartRefusalGesture()
        {
            BeginPublicAffectionGesture(routine, (int)CampusResponse.Refused);
        }
    }

    private sealed record PendingRoutineVoice(CampusSpeechLine Line, int Variant, CampusVoicePlayback Playback);
}