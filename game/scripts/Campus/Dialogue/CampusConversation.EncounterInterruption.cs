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
    private const int EncounterFriendshipAxis = 1;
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
        Target = 0,
        Observer = 1,
        Neither = 2,
        Pardon = 3,
    }

    private enum EncounterContestResult
    {
        Observer = 0,
        Target = 1,
        Neither = 2,
        Pardon = 3,
    }
    private CampusEncounterInterruption? _encounterInterruption;
    private CampusEncounterRequest? _interruptedEncounter;
    private Action<CampusEncounterInterruptionResult>? _encounterInterruptionFinished;
    private int _encounterInterruptionPhase;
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
        _action = interruption.Action;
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
        global::CharacterPreview receiverPreview = _preview;
        var partnerMember = _details.Roster[_partner];
        global::CharacterCard computedSelected = RosterCard.PreviewMember(partnerMember);
        bool preservePartnerLiquid = _action == (int)CampusAction.ContestEncounter && _partner != _encounterInterruption.ObserverSeat;
        receiverPreview.Display(
            computedSelected,
            conversationClip: NoInterruptionClip,
            preserveSkinLiquid: preservePartnerLiquid);
        global::RosterMember computedMember9 = _details.Roster[_interruptedPartner!.Value];
        var interruptionMember = RosterCard.PreviewMember(computedMember9);
        bool preserveOtherLiquid = _action == (int)CampusAction.ContestEncounter && _interruptedPartner != _encounterInterruption.ObserverSeat;
        _interruptionPreview!.Display(
            interruptionMember,
            conversationClip: NoInterruptionClip,
            preserveSkinLiquid: preserveOtherLiquid);
        float leftModelOffset = -InterruptionModelOffset;
        _preview.PlaceConversationModel(leftModelOffset, InterruptionModelYawDegrees);
        float rightModelYaw = -InterruptionModelYawDegrees;
        _interruptionPreview.PlaceConversationModel(InterruptionModelOffset, rightModelYaw);
        _preview.SetConversationPartner(_interruptionPreview);
        _interruptionPreview.SetConversationPartner(_preview);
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
            if (_encounterChoiceElapsed >= InterruptionChoiceTimeoutSeconds)
            {
                _encounterChoiceHandler = null;
                _interruptionChoices?.Hide();
                answer(_encounterChoiceDefault);
            }
        }
        else
        {
            TickEncounterInterruptionVoices();
        }

        return true;
    }

    private void AdvanceEncounterInterruption()
    {
        if (_encounterInterruptionComplete || _encounterInterruption is not { } task)
        {
            return;
        }

        int step = _encounterInterruptionPhase++;
        switch (task.Action)
        {
            case ThreeCharacterJoinAction:
                AdvanceThreeCharacterEncounter(
                    step,
                    Say,
                    Complete);
                break;
            case NativeEncounterInterruptionAction67:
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
            int speaker = step == (int)EncounterContestStep.TargetReply ? task.TargetSeat : task.OtherSeat;
            int row = IsReluctant(speaker) ? EncounterStopReluctantRow :
                _social.RelationshipLevel(speaker, task.ObserverSeat, EncounterLoveAxis) == StrongestEncounterRelationshipLevel ||
                _social.RelationshipLevel(speaker, task.ObserverSeat, EncounterFriendshipAxis) == StrongestEncounterRelationshipLevel ? EncounterStopLoveRow : EncounterStopNeutralRow;
            Say(speaker, row);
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
                        _encounterInterruptionPhase = (int)EncounterContestStep.Complete;
                    }

                    AdvanceEncounterInterruption();
                });
            }
            else
            {
                int computedSeat = task.TargetSeat;
                int computedRow = ReluctantWithoutLove(task.TargetSeat) ? EncounterContestReluctantTargetRow : EncounterContestTargetRow;
                Say(computedSeat, computedRow);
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
                    _encounterInterruptionChoice = answer >= (int)EncounterPartnerSelection.Neither ? (EncounterPartnerSelection)answer : selected == task.TargetSeat ? EncounterPartnerSelection.Target : EncounterPartnerSelection.Observer;
                    AdvanceEncounterInterruption();
                });
            }
            else
            {
                int result = _social.EncounterInterruptionContestResult(task.ObserverSeat, task.TargetSeat, task.OtherSeat);
                if (result == (int)EncounterContestResult.Neither && _social.HasTrait(task.OtherSeat, DeafInterruptionTrait))
                {
                    result = (int)EncounterContestResult.Pardon;
                }

                _encounterInterruptionChoice = (EncounterContestResult)result switch
                {
                    EncounterContestResult.Observer => EncounterPartnerSelection.Observer,
                    EncounterContestResult.Target => EncounterPartnerSelection.Target,
                    EncounterContestResult.Neither => EncounterPartnerSelection.Neither,
                    EncounterContestResult.Pardon => EncounterPartnerSelection.Pardon,
                    _ => (EncounterPartnerSelection)result,
                };
                _encounterInterruptionWinner = (EncounterContestResult)result switch
                {
                    EncounterContestResult.Observer => task.ObserverSeat,
                    EncounterContestResult.Target => task.TargetSeat,
                    EncounterContestResult.Neither or EncounterContestResult.Pardon => null,
                    _ => null,
                };
                int replyRow = _encounterInterruptionChoice switch
                {
                    EncounterPartnerSelection.Target or EncounterPartnerSelection.Observer => EncounterContestChosenRow,
                    EncounterPartnerSelection.Neither => EncounterContestNeitherRow,
                    EncounterPartnerSelection.Unmade or EncounterPartnerSelection.Pardon => EncounterContestPardonRow,
                    _ => EncounterContestPardonRow,
                };
                SayEncounterInterruptionPhase(task.OtherSeat, replyRow, _encounterInterruptionWinner);
            }
        }

        void Say(int seat, int row)
        {
            SayEncounterInterruptionPhase(seat, row);
        }

        int ReactionRow(int seat)
        {
            return _encounterInterruptionChoice switch
            {
                EncounterPartnerSelection.Target => ReluctantWithoutLove(seat) ? EncounterContestReluctantTargetResultRow : EncounterContestTargetResultRow,
                EncounterPartnerSelection.Observer => ReluctantWithoutLove(seat) ? EncounterContestReluctantObserverResultRow : EncounterContestObserverResultRow,
                EncounterPartnerSelection.Neither => EncounterContestNeitherResultRow,
                EncounterPartnerSelection.Unmade or EncounterPartnerSelection.Pardon => EncounterContestPardonResultRow,
                _ => EncounterContestPardonResultRow,
            };
        }

        bool IsReluctant(int seat)
        {
            return _interruptedEncounter is { Action: (int)CampusAction.ForceEncounter } original &&
            seat == original.RecipientSeat;
        }

        bool ReluctantWithoutLove(int seat)
        {
            return IsReluctant(seat) &&
            _social.RelationshipLevel(seat, _interruptedEncounter!.InitiatorSeat, EncounterLoveAxis) != StrongestEncounterRelationshipLevel;
        }

        void Complete()
        {
            _encounterInterruptionComplete = true;
            // 44DC90 only starts another high-detail scene for a non-null
            // winner paired with +64, and only when that new pair includes PC.
            bool restart = task.Action == (int)CampusAction.ContestEncounter && _encounterInterruptionWinner is { } winner &&
                (winner == _details.PlayerSeat || task.OtherSeat == _details.PlayerSeat);
            _voice.Stop();
            if (_encounterInterruptionFinished is { } finished)
            {
                int choice = (int)_encounterInterruptionChoice;
                var result = new CampusEncounterInterruptionResult(
                    task,
                    _encounterInterruptionResponse,
                    choice,
                    _encounterInterruptionWinner,
                    restart);
                finished(result);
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
        string computedName = fight ? "Fight" : _details.Roster[_partner].Given;
        int computedIndex = fight ? FightInterruptionChoiceSpriteIndex : PartnerInterruptionChoiceSpriteIndex;
        Add(
            computedName,
            FirstEncounterChoice,
            InterruptionFirstChoiceGroup,
            computedIndex,
            InterruptionFirstChoiceBounds);
        string computedName2 = fight ? "Avoid" : _details.Roster[_interruptedPartner!.Value].Given;
        int computedIndex2 = fight ? FightInterruptionChoiceSpriteIndex : PartnerInterruptionChoiceSpriteIndex;
        Add(
            computedName2,
            SecondEncounterChoice,
            InterruptionSecondChoiceGroup,
            computedIndex2,
            InterruptionSecondChoiceBounds);
        if (!fight || deaf)
        {
            string computedName3 = deaf ? "Pardon" : "Neither";
            int computedAnswer = fight ? (int)EncounterFightChoice.Pardon : deaf ? (int)EncounterPartnerSelection.Pardon : (int)EncounterPartnerSelection.Neither;
            int computedIndex3 = deaf ? PardonInterruptionChoiceSpriteIndex : PartnerInterruptionChoiceSpriteIndex;
            Add(
                computedName3,
                computedAnswer,
                InterruptionThirdChoiceGroup,
                computedIndex3,
                InterruptionThirdChoiceBounds);
        }

        void Add(
            string name,
            int answer,
            int group,
            int index,
            Rect2 bounds)
        {
            AddDialogueChoice(
                _interruptionChoices,
                name,
                group,
                index,
                bounds).Pressed += () =>
            {
                if (_encounterChoiceHandler is not { } handler)
                {
                    return;
                }

                _encounterChoiceHandler = null;
                _interruptionChoices.Hide();
                CueRequested?.Invoke(CampusCue.Confirm);
                handler(answer);
            };
        }
    }
}
