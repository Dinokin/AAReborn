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
    private const int ManualContestDecisionMinimumMilliseconds = 1000;
    private const int ManualContestDecisionDelayChoices = 1001;
    private const double ManualContestMillisecondsPerSecond = 1000;
    private double _manualContestDecisionDelay;
    private bool _waitingForManualContestDecision;
    private int? _pendingManualContestChoice;
    private CampusConversationContestResult _manualContestResult;
    private AudioStreamPlayer? _manualContestChallengeVoice;

    private void InitializeManualContestDecisionDelay()
    {
        // 44FB60 seeds this once per conversation for the NPC decision at 44D210.
        _manualContestDecisionDelay = (ManualContestDecisionMinimumMilliseconds + CampusSocialState.Draw() % ManualContestDecisionDelayChoices) / ManualContestMillisecondsPerSecond;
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
                _voice.Stop();
                if (_social.CompleteManualContest(task, _manualContestResult, CampusSocialState.Draw))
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
            var response = _social.ResolveManualContestChallenge(task, CampusSocialState.Draw);
            int reply = response switch
            {
                CampusResponse.Accepted => ManualContestAcceptedRow,
                CampusResponse.Refused => ManualContestRefusedRow,
                CampusResponse.Pardon => EncounterContestPardonRow,
                _ => throw new ArgumentOutOfRangeException(nameof(response)),
            };
            if (response == CampusResponse.Refused)
            {
                _manualContestResult = CampusConversationContestResult.ChallengeAvoided;
                _encounterInterruptionStep = (int)EncounterContestStep.Complete;
            }
            SayEncounterInterruptionPhase(task.Selected, reply);
        }

        void AnswerChallenge(int answer)
        {
            switch ((EncounterFightChoice)answer)
            {
                case EncounterFightChoice.Fight:
                    break;
                case EncounterFightChoice.Avoid:
                    _manualContestResult = CampusConversationContestResult.ChallengeAvoided;
                    _encounterInterruptionStep = (int)EncounterContestStep.Complete;
                    break;
                case EncounterFightChoice.Pardon:
                    // In the challenge phase, 44DAB0 applies result 2 for Pardon.
                    _manualContestResult = CampusConversationContestResult.Neither;
                    _encounterInterruptionStep = (int)EncounterContestStep.Complete;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(answer));
            }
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
            _manualContestResult = _social.SelectManualContestResult(task, CampusSocialState.Draw);
            int decisionRow = _manualContestResult switch
            {
                CampusConversationContestResult.Observer or CampusConversationContestResult.ApproachedParticipant => ManualContestChosenRow,
                CampusConversationContestResult.Neither => ManualContestNeitherRow,
                CampusConversationContestResult.Pardon => EncounterContestPardonRow,
                CampusConversationContestResult.Unresolved => ManualContestUnresolvedRow,
                _ => throw new InvalidOperationException(),
            };
            RecordDecision();
            SayEncounterInterruptionPhase(task.OtherSeat, decisionRow, _encounterInterruptionWinner);
        }

        void ChooseNpc(int answer)
        {
            _manualContestResult = (EncounterPartnerSelection)answer switch
            {
                EncounterPartnerSelection.ApproachedParticipant => CampusConversationContestResult.ApproachedParticipant,
                EncounterPartnerSelection.Observer => CampusConversationContestResult.Observer,
                EncounterPartnerSelection.Neither => CampusConversationContestResult.Neither,
                EncounterPartnerSelection.Pardon => CampusConversationContestResult.Pardon,
                _ => throw new ArgumentOutOfRangeException(nameof(answer)),
            };
            RecordDecision();
            AdvanceEncounterInterruption();
        }

        void RecordDecision()
        {
            _encounterInterruptionWinner = _manualContestResult switch
            {
                CampusConversationContestResult.ApproachedParticipant => task.Selected,
                CampusConversationContestResult.Observer => task.Observer,
                CampusConversationContestResult.Neither or CampusConversationContestResult.Pardon or CampusConversationContestResult.Unresolved => null,
                _ => throw new InvalidOperationException(),
            };
            _social.RecordManualContestDecision(task, _encounterInterruptionWinner);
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
            int reactionRow = _manualContestResult switch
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
        if (CharacterVoice.LoadClip(Assets.Instance, line.Voice(member.Personality)) is not { } voice)
            return;

        _manualContestChallengeVoice = new()
        {
            Name = "ContestChallengeVoice"
        };
        AddChild(_manualContestChallengeVoice);
        PlayConversationVoice(voice, member, member.Personality, _manualContestChallengeVoice);
    }
}
