using Godot;

internal sealed record CampusEncounterInterruptionResult(
    CampusEncounterInterruption Interruption,
    int Response,
    int Choice,
    int? WinnerSeat,
    bool Restart);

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
    private const int DeafInterruptionTrait = 34;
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

    private enum EncounterPartnerSelection
    {
        Unmade = -1,
        ApproachedParticipant = 0,
        Observer = 1,
        Neither = 2,
        Pardon = 3,
    }

    private enum EncounterContestResult
    {
        Observer = 0,
        ApproachedParticipant = 1,
        Neither = 2,
        Pardon = 3,
    }
    private CampusEncounterInterruption? _encounterInterruption;
    private CampusEncounterRequest? _interruptedEncounter;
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
    internal CampusEncounterRequest? InterruptedEncounter
    {
        get
        {
            return _interruptedEncounter;
        }
    }

    internal void ConfigureEncounterInterruption(CampusEncounterInterruption interruption,
        CampusEncounterRequest request, Action<CampusEncounterInterruptionResult> finished)
    {
        _encounterInterruption = interruption;
        _interruptedEncounter = request;
        _encounterInterruptionFinished = finished;
        _actionId = interruption.ActionId;
        var npcs = new[]
        {
            interruption.ObserverSeat,
            interruption.TargetSeat,
            interruption.OtherSeat
        }
            .Where(
                seat => seat != _details.PlayerSeat).ToArray();
        _partner = npcs[0];
        _interruptedPartner = npcs[1];
    }

    private bool StartEncounterInterruption()
    {
        if (_encounterInterruption is null)
        {
            return false;
        }

        _categories.Hide();
        _actions.Hide();
        global::CharacterPreview partnerPreview = _preview;
        var partnerMember = _details.Roster[_partner];
        global::CharacterCard partnerCard = CharacterCards.PreviewMember(partnerMember);
        bool preservePartnerLiquid = _actionId == (int)CampusAction.ContestEncounter && _partner != _encounterInterruption.ObserverSeat;
        partnerPreview.Display(
            partnerCard,
            conversationClip: NoInterruptionClip,
            preserveSkinLiquid: preservePartnerLiquid);
        global::RosterMember otherParticipantMember = _details.Roster[_interruptedPartner!.Value];
        var interruptionMember = CharacterCards.PreviewMember(otherParticipantMember);
        bool preserveOtherLiquid = _actionId == (int)CampusAction.ContestEncounter && _interruptedPartner != _encounterInterruption.ObserverSeat;
        _interruptionPreview!.Display(
            interruptionMember,
            conversationClip: NoInterruptionClip,
            preserveSkinLiquid: preserveOtherLiquid);
        float leftModelOffset = -InterruptionModelOffset;
        // 44C860 leaves both NPCs facing forward when the PC is approached.
        float leftModelYaw = _actionId == (int)CampusAction.ContestConversation && _encounterInterruption.TargetSeat == _details.PlayerSeat ? 0 : InterruptionModelYawDegrees;
        _preview.PlaceConversationModel(leftModelOffset, leftModelYaw);
        float rightModelYaw = -leftModelYaw;
        _interruptionPreview.PlaceConversationModel(InterruptionModelOffset, rightModelYaw);
        _preview.SetConversationPartner(_interruptionPreview);
        _interruptionPreview.SetConversationPartner(_preview);
        if (_actionId == (int)CampusAction.ContestConversation)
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
            case StopEncounterAction:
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
                    int selected = answer == FirstEncounterChoice ? _partner : _interruptedPartner!.Value;
                    _encounterInterruptionWinner = answer < (int)EncounterPartnerSelection.Neither ? selected : null;
                    _encounterInterruptionChoice = answer >= (int)EncounterPartnerSelection.Neither ? (EncounterPartnerSelection)answer : selected == task.TargetSeat ? EncounterPartnerSelection.ApproachedParticipant : EncounterPartnerSelection.Observer;
                    AdvanceEncounterInterruption();
                });
            }
            else
            {
                int contestResult = _social.EncounterInterruptionContestResult(task.ObserverSeat, task.TargetSeat, task.OtherSeat);
                if (contestResult == (int)EncounterContestResult.Neither && _social.HasTrait(task.OtherSeat, DeafInterruptionTrait))
                {
                    contestResult = (int)EncounterContestResult.Pardon;
                }

                _encounterInterruptionChoice = (EncounterContestResult)contestResult switch
                {
                    EncounterContestResult.Observer => EncounterPartnerSelection.Observer,
                    EncounterContestResult.ApproachedParticipant => EncounterPartnerSelection.ApproachedParticipant,
                    EncounterContestResult.Neither => EncounterPartnerSelection.Neither,
                    EncounterContestResult.Pardon => EncounterPartnerSelection.Pardon,
                    _ => (EncounterPartnerSelection)contestResult,
                };
                _encounterInterruptionWinner = (EncounterContestResult)contestResult switch
                {
                    EncounterContestResult.Observer => task.ObserverSeat,
                    EncounterContestResult.ApproachedParticipant => task.TargetSeat,
                    EncounterContestResult.Neither or EncounterContestResult.Pardon => null,
                    _ => null,
                };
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
            return _interruptedEncounter is { ActionId: (int)CampusAction.ForceEncounter } original &&
            participantSeat == original.RecipientSeat;
        }

        bool ReluctantWithoutLove(int participantSeat)
        {
            return IsReluctant(participantSeat) &&
            _social.RelationshipLevel(participantSeat, _interruptedEncounter!.InitiatorSeat, EncounterLoveAxis) != StrongestEncounterRelationshipLevel;
        }

        void Complete()
        {
            _encounterInterruptionComplete = true;
            // 44DC90 only starts another high-detail scene for a non-null
            // winner paired with +64, and only when that new pair includes PC.
            bool restartEncounter = task.ActionId == (int)CampusAction.ContestEncounter && _encounterInterruptionWinner is { } winner &&
                (winner == _details.PlayerSeat || task.OtherSeat == _details.PlayerSeat);
            _voice.Stop();
            if (_encounterInterruptionFinished is { } finished)
            {
                int choice = (int)_encounterInterruptionChoice;
                var interruptionResult = new CampusEncounterInterruptionResult(
                    task,
                    _encounterInterruptionResponse,
                    choice,
                    _encounterInterruptionWinner,
                    restartEncounter);
                finished(interruptionResult);
            }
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
        string firstChoiceName = fight ? "Fight" : _details.Roster[_partner].Given;
        int firstChoiceArtIndex = fight ? FightInterruptionChoiceSpriteIndex : PartnerInterruptionChoiceSpriteIndex;
        Add(
            firstChoiceName,
            FirstEncounterChoice,
            InterruptionFirstChoiceGroup,
            firstChoiceArtIndex,
            InterruptionFirstChoiceBounds);
        string secondChoiceName = fight ? "Avoid" : _details.Roster[_interruptedPartner!.Value].Given;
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
                deaf && _actionId != (int)CampusAction.ContestConversation ? (int)EncounterPartnerSelection.Pardon : (int)EncounterPartnerSelection.Neither;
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
                if (_actionId == (int)CampusAction.ContestConversation)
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
