using Godot;
using AAReborn.Characters;
using AAReborn.Characters.Rendering.HighDetail;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private const int EncounterStopOpeningRow = 367;
    private const int EncounterStopNeutralRow = 368;
    private const int EncounterStopLoveRow = 369;
    private const int EncounterStopReluctantRow = 370;
    private const int EncounterContestOpeningRow = 356;
    private const int EncounterContestTargetRow = 357;
    private const int EncounterContestReluctantTargetRow = 358;
    private const int EncounterContestChallengeRow = 359;
    private const int EncounterContestChosenRow = 360;
    private const int EncounterContestNeitherRow = 361;
    private const int EncounterContestTargetResultRow = 362;
    private const int EncounterContestReluctantTargetResultRow = 363;
    private const int EncounterContestObserverResultRow = 364;
    private const int EncounterContestReluctantObserverResultRow = 365;
    private const int EncounterContestNeitherResultRow = 366;
    private const int EncounterContestPardonRow = 443;
    private const int EncounterContestPardonResultRow = 529;
    private const int FirstEncounterChoice = 0;
    private const int SecondEncounterChoice = 1;
    private const int DeafInterruptionTrait = CampusConversationSession.DeafInterruptionTrait;
    private const int EncounterLoveAxis = 0;
    private const int EncounterLikeAxis = 1;
    private const int StrongestEncounterRelationshipLevel = 0;
    private const int FightInterruptionChoiceSpriteIndex = 8;
    private const int PartnerInterruptionChoiceSpriteIndex = 4;
    private const int PardonInterruptionChoiceSpriteIndex = 0;

    private enum EncounterContestStep
    {
        Opening = 0,
        TargetReply = 1,
        Challenge = 2,
        PartnerChoice = 3,
        ObserverResult = 4,
        TargetResult = 5,
        Complete = 6,
    }

    private enum EncounterFightChoice
    {
        Fight = 0,
        Avoid = 1,
        Pardon = 2,
    }

    private CampusEncounterInterruption? _encounterInterruption;
    private Action<CampusEncounterInterruptionResult>? _encounterInterruptionFinished;
    private int _encounterInterruptionStep;
    private int _encounterInterruptionSpeaker;
    private int _encounterInterruptionResponse = (int)CampusResponse.Accepted;
    private EncounterPartnerSelection _encounterInterruptionChoice = EncounterPartnerSelection.Unmade;
    private int? _encounterInterruptionWinner;
    private Action<int>? _encounterChoiceHandler;
    private double _encounterChoiceElapsed;
    private int _encounterChoiceDefault;
    private bool _encounterInterruptionComplete;
    internal event Action<CampusThreeCharacterEncounter>? ThreeCharacterEncounterStarted;
    internal CampusEncounterInterruptionResult? EncounterResult
    {
        get; private set;
    }
    internal CampusEncounterRequest? InterruptedEncounter => _session.InterruptedEncounter;

    internal void ConfigureEncounterInterruption(CampusEncounterInterruption interruption,
        CampusEncounterRequest request, Action<CampusEncounterInterruptionResult> finished)
    {
        _encounterInterruption = interruption;
        _encounterInterruptionFinished = finished;
        _session.ConfigureEncounterInterruption(interruption, request);
    }

    private bool StartEncounterInterruption()
    {
        if (_encounterInterruption is null)
        {
            return false;
        }

        _categories.Hide();
        _actions.Hide();
        CharacterPreview partnerPreview = _preview;
        CharacterCard partnerCard = GameplayCard(partnerPreview, _session.Partner);
        bool preservePartnerLiquid = _session.Action == (int)CampusAction.ContestEncounter && _session.Partner != _encounterInterruption.ObserverSeat;
        partnerPreview.Display(
            partnerCard,
            conversationClip: NoInterruptionClip,
            preserveSkinLiquid: preservePartnerLiquid);
        var interruptionMember = GameplayCard(_interruptionPreview!, _session.InterruptedPartner!.Value);
        bool preserveOtherLiquid = _session.Action == (int)CampusAction.ContestEncounter && _session.InterruptedPartner != _encounterInterruption.ObserverSeat;
        _interruptionPreview!.Display(
            interruptionMember,
            conversationClip: NoInterruptionClip,
            preserveSkinLiquid: preserveOtherLiquid);
        float leftModelOffset = -InterruptionModelOffset;
        // 44C860 leaves both NPCs facing forward when the PC is approached.
        float leftModelYaw = _session.Action == (int)CampusAction.ContestConversation && _encounterInterruption.TargetSeat == _details.PlayerSeat ? 0 : InterruptionModelYawDegrees;
        _preview.PlaceConversationModel(leftModelOffset, leftModelYaw);
        float rightModelYaw = -leftModelYaw;
        _interruptionPreview.PlaceConversationModel(InterruptionModelOffset, rightModelYaw);
        _preview.SetConversationPartner(_interruptionPreview);
        _interruptionPreview.SetConversationPartner(_preview);
        if (_session.Action == (int)CampusAction.ContestConversation)
            InitializeManualContestDecisionDelay();

        AdvanceEncounterInterruption();

        return true;
    }

    private bool TickEncounterInterruption(double delta)
    {
        if (_encounterInterruption is null)
        {
            return false;
        }

        if (_encounterChoiceHandler is { } answer)
        {
            _encounterChoiceElapsed += delta;
            bool timedOut = _encounterChoiceElapsed >= InterruptionChoiceTimeoutSeconds;
            int? choice = timedOut ? _encounterChoiceDefault : _pendingManualContestChoice;
            if (choice is { } selected)
            {
                _encounterChoiceHandler = null;
                _pendingManualContestChoice = null;
                _interruptionChoices?.Hide();
                if (!timedOut)
                    CueRequested?.Invoke(CampusCue.Confirm);

                answer(selected);
            }
        }
        else
        {
            TickEncounterInterruptionVoices(delta);
        }

        return true;
    }

    private void AdvanceEncounterInterruption()
    {
        if (_encounterInterruptionComplete || _encounterInterruption is not { } task)
        {
            return;
        }

        int step = _encounterInterruptionStep++;
        switch (task.ActionId)
        {
            case (int)CampusAction.ContestConversation:
                AdvanceManualContest((EncounterContestStep)step);
                break;
            case ThreeCharacterJoinAction:
                AdvanceThreeCharacterEncounter(
                    step,
                    Say,
                    Complete);
                break;
            case (int)CampusAction.EncounterObserved:
                AdvanceEncounterStop();
                break;
            default:
                AdvanceEncounterContest();
                break;
        }

        void AdvanceEncounterStop()
        {
            switch ((EncounterContestStep)step)
            {
                case EncounterContestStep.Opening:
                    Say(task.ObserverSeat, EncounterStopOpeningRow);
                    break;
                case EncounterContestStep.TargetReply:
                case EncounterContestStep.Challenge:
                    ReadEncounterStopReply();
                    break;
                case EncounterContestStep.PartnerChoice:
                case EncounterContestStep.ObserverResult:
                case EncounterContestStep.TargetResult:
                case EncounterContestStep.Complete:
                default:
                    Complete();
                    break;
            }
        }

        void ReadEncounterStopReply()
        {
            int speakerSeat = step == (int)EncounterContestStep.TargetReply ? task.TargetSeat : task.OtherSeat;
            int replyRow = IsReluctant(speakerSeat) ? EncounterStopReluctantRow :
                _social.RelationshipLevel(speakerSeat, task.ObserverSeat, EncounterLoveAxis) == StrongestEncounterRelationshipLevel ||
                _social.RelationshipLevel(speakerSeat, task.ObserverSeat, EncounterLikeAxis) == StrongestEncounterRelationshipLevel ? EncounterStopLoveRow : EncounterStopNeutralRow;
            Say(speakerSeat, replyRow);
        }

        void AdvanceEncounterContest()
        {
            // 44CB90: roles are intervenor (+5C), approached participant (+60),
            // and that participant's original partner (+64). The PC never speaks.
            switch ((EncounterContestStep)step)
            {
                case EncounterContestStep.Opening:
                    Say(task.ObserverSeat, EncounterContestOpeningRow);
                    break;
                case EncounterContestStep.TargetReply:
                    ReadEncounterTargetReply();
                    break;
                case EncounterContestStep.Challenge:
                    Say(task.ObserverSeat, EncounterContestChallengeRow);
                    break;
                case EncounterContestStep.PartnerChoice:
                    ReadEncounterPartnerChoice();
                    break;
                case EncounterContestStep.ObserverResult:
                    int observerRow = ReactionRow(task.ObserverSeat);
                    Say(task.ObserverSeat, observerRow);
                    break;
                case EncounterContestStep.TargetResult:
                    int targetRow = ReactionRow(task.TargetSeat);
                    Say(task.TargetSeat, targetRow);
                    break;
                case EncounterContestStep.Complete:
                default:
                    Complete();
                    break;
            }
        }

        void ReadEncounterTargetReply()
        {
            if (task.TargetSeat == _details.PlayerSeat)
            {
                // Menu mode 5: Fight / Avoid / Pardon, with a ten-second limit.
                Choice(
                    fight: true,
                    answer =>
                {
                    _encounterInterruptionResponse = (EncounterFightChoice)answer switch
                    {
                        EncounterFightChoice.Fight => (int)CampusResponse.Accepted,
                        EncounterFightChoice.Avoid => (int)CampusResponse.Refused,
                        EncounterFightChoice.Pardon => (int)CampusResponse.Pardon,
                        _ => (int)CampusResponse.Pardon,
                    };
                    if (answer != (int)EncounterFightChoice.Fight)
                    {
                        _encounterInterruptionStep = (int)EncounterContestStep.Complete;
                    }

                    AdvanceEncounterInterruption();
                });
            }
            else
            {
                int targetSeat = task.TargetSeat;
                int targetReplyRow = ReluctantWithoutLove(task.TargetSeat) ? EncounterContestReluctantTargetRow : EncounterContestTargetRow;
                Say(targetSeat, targetReplyRow);
            }

        }

        void ReadEncounterPartnerChoice()
        {
            if (task.OtherSeat == _details.PlayerSeat)
            {
                // Mode 3 chooses the left or right NPC, or neither.
                Choice(
                    fight: false,
                    answer =>
                {
                    var decision = _session.SelectEncounterPartner(task, answer, answer == FirstEncounterChoice);
                    _encounterInterruptionWinner = decision.Winner;
                    _encounterInterruptionChoice = decision.Choice;
                    AdvanceEncounterInterruption();
                });
            }
            else
            {
                var decision = _session.ResolveNpcEncounterDecision(task);
                _encounterInterruptionChoice = decision.Choice;
                _encounterInterruptionWinner = decision.Winner;
                int replyRow = _encounterInterruptionChoice switch
                {
                    EncounterPartnerSelection.ApproachedParticipant or EncounterPartnerSelection.Observer => EncounterContestChosenRow,
                    EncounterPartnerSelection.Neither => EncounterContestNeitherRow,
                    EncounterPartnerSelection.Unmade or EncounterPartnerSelection.Pardon => EncounterContestPardonRow,
                    _ => EncounterContestPardonRow,
                };
                SayEncounterInterruptionPhase(task.OtherSeat, replyRow, _encounterInterruptionWinner);
            }
        }

        void Say(int speakerSeat, int scriptRow)
        {
            SayEncounterInterruptionPhase(speakerSeat, scriptRow);
        }

        int ReactionRow(int speakerSeat)
        {
            return _encounterInterruptionChoice switch
            {
                EncounterPartnerSelection.ApproachedParticipant => ReluctantWithoutLove(speakerSeat) ? EncounterContestReluctantTargetResultRow : EncounterContestTargetResultRow,
                EncounterPartnerSelection.Observer => ReluctantWithoutLove(speakerSeat) ? EncounterContestReluctantObserverResultRow : EncounterContestObserverResultRow,
                EncounterPartnerSelection.Neither => EncounterContestNeitherResultRow,
                EncounterPartnerSelection.Unmade or EncounterPartnerSelection.Pardon => EncounterContestPardonResultRow,
                _ => EncounterContestPardonResultRow,
            };
        }

        bool IsReluctant(int participantSeat)
        {
            return _session.InterruptedEncounter is { ActionId: (int)CampusAction.ForceEncounter } original &&
            participantSeat == original.RecipientSeat;
        }

        bool ReluctantWithoutLove(int participantSeat)
        {
            return IsReluctant(participantSeat) &&
            _social.RelationshipLevel(participantSeat, _session.InterruptedEncounter!.InitiatorSeat, EncounterLoveAxis) != StrongestEncounterRelationshipLevel;
        }

        void Complete()
        {
            _encounterInterruptionComplete = true;
            var result = _session.ResolveEncounterInterruption(task, _encounterInterruptionResponse, new(_encounterInterruptionChoice, _encounterInterruptionWinner));
            _voice.Stop();
            _encounterInterruptionFinished?.Invoke(result);
        }
    }

    private void Choice(bool fight, Action<int> answered)
    {
        _voice.Stop();
        _phase = Phase.EncounterInterruptionChoice;
        _caption.Text = "";
        _encounterChoiceHandler = answered;
        _encounterChoiceElapsed = 0;
        bool deaf = _social.HasTrait(_details.PlayerSeat, DeafInterruptionTrait);
        _encounterChoiceDefault = fight ? deaf ? (int)EncounterFightChoice.Pardon : (int)EncounterFightChoice.Avoid : deaf ? (int)EncounterPartnerSelection.Pardon : (int)EncounterPartnerSelection.Neither;
        _interruptionChoices?.QueueFree();
        _interruptionChoices = new Control
        {
            Name = "EncounterChoices",
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(_interruptionChoices);
        string firstChoiceName = fight ? "Fight" : _details.Roster[_session.Partner].Given;
        int firstChoiceArtIndex = fight ? FightInterruptionChoiceSpriteIndex : PartnerInterruptionChoiceSpriteIndex;
        Add(
            firstChoiceName,
            FirstEncounterChoice,
            InterruptionFirstChoiceGroup,
            firstChoiceArtIndex,
            InterruptionFirstChoiceBounds);
        string secondChoiceName = fight ? "Avoid" : _details.Roster[_session.InterruptedPartner!.Value].Given;
        int secondChoiceArtIndex = fight ? FightInterruptionChoiceSpriteIndex : PartnerInterruptionChoiceSpriteIndex;
        Add(
            secondChoiceName,
            SecondEncounterChoice,
            InterruptionSecondChoiceGroup,
            secondChoiceArtIndex,
            InterruptionSecondChoiceBounds);
        if (!fight || deaf)
        {
            string thirdChoiceName = deaf ? "Pardon" : "Neither";
            // 46FD20 writes slot 2 for a click. Mode 3's Deaf timeout writes slot 3.
            int thirdChoiceAnswer = fight ? (int)EncounterFightChoice.Pardon :
                deaf && _session.Action != (int)CampusAction.ContestConversation ? (int)EncounterPartnerSelection.Pardon : (int)EncounterPartnerSelection.Neither;
            int thirdChoiceArtIndex = deaf ? PardonInterruptionChoiceSpriteIndex : PartnerInterruptionChoiceSpriteIndex;
            Add(
                thirdChoiceName,
                thirdChoiceAnswer,
                InterruptionThirdChoiceGroup,
                thirdChoiceArtIndex,
                InterruptionThirdChoiceBounds);
        }

        void Add(
            string name,
            int answer,
            int group,
            int artIndex,
            Rect2 bounds)
        {
            AddDialogueChoice(
                _interruptionChoices,
                name,
                group,
                artIndex,
                bounds).Pressed += HandlePress;

            void HandlePress()
            {
                if (_encounterChoiceHandler is not { } handler)
                {
                    return;
                }
                if (_session.Action == (int)CampusAction.ContestConversation)
                {
                    _pendingManualContestChoice ??= answer;

                    return;
                }

                _encounterChoiceHandler = null;
                _interruptionChoices.Hide();
                CueRequested?.Invoke(CampusCue.Confirm);
                handler(answer);
            }
        }
    }
}
