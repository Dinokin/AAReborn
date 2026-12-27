using AAReborn.AssetLoading;
using AAReborn.Audio;
using AAReborn.Characters;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Conversations;
using AAReborn.Gameplay.Actions.Dialogue;
using Godot;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private AudioStreamPlayer? _manualContestChallengeVoice;
    private VoiceMouth? _observerChallengeMouth;
    private QueuedDialogueVoice? _pendingObserverChallenge;

    private void ShowContestReaction(CampusInterruptionCue cue)
    {
        if (cue.Winner == cue.Speaker && cue.Speaker != _details.PlayerSeat)
        {
            // 44E030 turns the winner as their result line initializes.
            if (cue.Speaker == _session.Partner)
                _preview.TurnConversationModel(-InterruptionModelYawDegrees);
            else
                _interruptionPreview!.TurnConversationModel(_session.ManualIntervention!.OtherSeat == _details.PlayerSeat ? InterruptionModelYawDegrees : -InterruptionModelYawDegrees);
        }

        SayEncounterInterruptionPhase(cue.Speaker, cue.Row);
    }

    private void PlayObserverChallenge(int observer, int row)
    {
        // 44D0E0 starts both NPCs. The approached actor holds the shared script cursor.
        RosterMember member = _details.Roster[observer];
        EncounterPhaseScript script = _dialogue.ReadEncounterPhaseScript(member.Personality, row);

        if (script.Lines.Length == 0)
            return;

        SetContestGaze(script.Lines);
        CampusConversationLine line = script.Lines[0];
        _interruptionPreview!.SetConversationPose(line.Clip, line.Face);

        if (CharacterVoice.ResolveMember(Assets.Instance, member.Personality, line.File) is { } resource)
            _pendingObserverChallenge = new QueuedDialogueVoice(resource, true);
    }

    private void StartObserverChallenge(PreparedDialogueVoice voice)
    {
        RosterMember member = _details.Roster[_session.ManualIntervention!.Observer];

        _manualContestChallengeVoice = new AudioStreamPlayer
        {
            Name = "ContestChallengeVoice"
        };

        AddChild(_manualContestChallengeVoice);
        PlayConversationVoice(voice.Stream, member, _manualContestChallengeVoice);
        _observerChallengeMouth = voice.Mouth;

        if (_presentLineVoice is not null)
            _interruptionPreview!.SetConversationVoice(_manualContestChallengeVoice, _observerChallengeMouth);
    }
}