using Godot;
using AAReborn.AssetLoading;
using AAReborn.Audio;
using AAReborn.Characters;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private const int ManualContestOpeningRow = 339;
    private const int ManualContestAcceptedRow = 340;
    private const int ManualContestRefusedRow = 341;
    private const int ManualContestChallengeRow = 342;
    private const int ManualContestChosenRow = 343;
    private const int ManualContestNeitherRow = 344;
    private const int ManualContestUnresolvedRow = 345;
    private const int ManualContestApproachedWonRow = 346;
    private const int ManualContestObserverWonRow = 347;
    private const int ManualContestNeitherResultRow = 348;
    private const int ManualContestUnresolvedResultRow = 349;
    private double _manualContestDecisionDelay;
    private bool _waitingForManualContestDecision;
    private AudioStreamPlayer? _manualContestChallengeVoice;
    private QueuedDialogueVoice? _pendingObserverChallenge;
    private VoiceMouth? _observerChallengeMouth;

    private void InitializeManualContestDecisionDelay()
    {
        _manualContestDecisionDelay = CampusConversationSession.DrawManualContestDecisionDelay();
    }

    private void AdvanceManualContest(EncounterContestStep step)
    {
        var task = _session.ManualIntervention!;
        switch (step)
        {
            case EncounterContestStep.Opening:
                SayEncounterInterruptionPhase(task.Observer, ManualContestOpeningRow);
                break;
            case EncounterContestStep.TargetReply:
                ReadChallengeReply();
                break;
            case EncounterContestStep.Challenge:
                if (task.Selected != _details.PlayerSeat)
                    PlayObserverChallenge(task.Observer);

                int speaker = task.Selected == _details.PlayerSeat ? task.Observer : task.Selected;
                SayEncounterInterruptionPhase(speaker, ManualContestChallengeRow, contestChallenge: true);
                break;
            case EncounterContestStep.PartnerChoice:
                ReadPartnerDecision();
                break;
            case EncounterContestStep.ObserverResult:
                ReadResult(task.Observer);
                break;
            case EncounterContestStep.TargetResult:
                ReadResult(task.Selected);
                break;
            case EncounterContestStep.Complete:
                _encounterInterruptionComplete = true;
                StopLineVoice();
                if (_session.CompleteManualContest())
                    Closed?.Invoke();

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(step));
        }

        void ReadChallengeReply()
        {
            if (task.Selected == _details.PlayerSeat)
            {
                Choice(fight: true, AnswerChallenge);

                return;
            }
            var response = _session.ResolveManualContestChallenge();
            int reply = response switch
            {
                CampusResponse.Accepted => ManualContestAcceptedRow,
                CampusResponse.Refused => ManualContestRefusedRow,
                CampusResponse.Pardon => EncounterContestPardonRow,
                _ => throw new ArgumentOutOfRangeException(nameof(response)),
            };
            if (response == CampusResponse.Refused)
                _encounterInterruptionStep = (int)EncounterContestStep.Complete;
            SayEncounterInterruptionPhase(task.Selected, reply);
        }

        void AnswerChallenge(int answer)
        {
            if (_session.SetManualContestChallengeAnswer((EncounterFightChoice)answer))
                _encounterInterruptionStep = (int)EncounterContestStep.Complete;

            AdvanceEncounterInterruption();
        }

        void ReadPartnerDecision()
        {
            if (task.OtherSeat == _details.PlayerSeat)
            {
                Choice(fight: false, ChooseNpc);

                return;
            }
            if (!_waitingForManualContestDecision)
            {
                _waitingForManualContestDecision = true;
                _encounterInterruptionStep = (int)EncounterContestStep.PartnerChoice;
                _lineIndex = 0;
                _lines = [];
                _remaining = _manualContestDecisionDelay;

                return;
            }
            _waitingForManualContestDecision = false;
            _encounterInterruptionWinner = _session.DecideManualContest(null);
            int decisionRow = _session.ManualContestResult switch
            {
                CampusConversationContestResult.Observer or CampusConversationContestResult.ApproachedParticipant => ManualContestChosenRow,
                CampusConversationContestResult.Neither => ManualContestNeitherRow,
                CampusConversationContestResult.Pardon => EncounterContestPardonRow,
                CampusConversationContestResult.Unresolved => ManualContestUnresolvedRow,
                _ => throw new InvalidOperationException(),
            };
            SayEncounterInterruptionPhase(task.OtherSeat, decisionRow, _encounterInterruptionWinner);
        }

        void ChooseNpc(int answer)
        {
            _encounterInterruptionWinner = _session.DecideManualContest((EncounterPartnerSelection)answer);
            AdvanceEncounterInterruption();
        }

        void ReadResult(int speaker)
        {
            if (_encounterInterruptionWinner == speaker && speaker != _details.PlayerSeat)
            {
                // 44E030 turns the winner as their result line initializes.
                if (speaker == _session.Partner)
                    _preview.TurnConversationModel(-InterruptionModelYawDegrees);
                else
                    _interruptionPreview!.TurnConversationModel(task.OtherSeat == _details.PlayerSeat ? InterruptionModelYawDegrees : -InterruptionModelYawDegrees);
            }
            int reactionRow = _session.ManualContestResult switch
            {
                CampusConversationContestResult.ApproachedParticipant => ManualContestApproachedWonRow,
                CampusConversationContestResult.Observer => ManualContestObserverWonRow,
                CampusConversationContestResult.Neither => ManualContestNeitherResultRow,
                CampusConversationContestResult.Pardon => EncounterContestPardonResultRow,
                CampusConversationContestResult.Unresolved => ManualContestUnresolvedResultRow,
                _ => throw new InvalidOperationException(),
            };
            SayEncounterInterruptionPhase(speaker, reactionRow);
        }
    }

    private void PlayObserverChallenge(int observer)
    {
        // 44D0E0 starts both NPCs. The approached actor holds the shared script cursor.
        var member = _details.Roster[observer];
        var script = ReadEncounterPhaseScript(member.Personality, ManualContestChallengeRow);
        if (script.Lines.Length == 0)
            return;

        SetContestGaze(script.Lines);
        var line = script.Lines[0];
        _interruptionPreview!.SetConversationPose(line.Clip, line.Face);
        if (CharacterVoice.ResolveMember(Assets.Instance, member.Personality, line.File) is { } resource)
            _pendingObserverChallenge = new(resource, animateMouth: true);
    }

    private void StartObserverChallenge(PreparedDialogueVoice voice)
    {
        var member = _details.Roster[_session.ManualIntervention!.Observer];
        _manualContestChallengeVoice = new()
        {
            Name = "ContestChallengeVoice"
        };
        AddChild(_manualContestChallengeVoice);
        PlayConversationVoice(voice.Stream, member, member.Personality, _manualContestChallengeVoice);
        _observerChallengeMouth = voice.Mouth;
        if (_presentLineVoice is not null)
            _interruptionPreview!.SetConversationVoice(_manualContestChallengeVoice, _observerChallengeMouth);
    }
}
