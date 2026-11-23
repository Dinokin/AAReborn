using AAReborn.Characters.Appearance;
using AAReborn.Formats.Original;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Modules.Compatibility.AA2U;

namespace AAReborn.Gameplay.Actions;

internal readonly record struct CampusGustAnswer(CampusResponse Response, bool WantsReaction);

internal enum EncounterPartnerSelection
{
    Unmade = -1,
    ApproachedParticipant = 0,
    Observer = 1,
    Neither = 2,
    Pardon = 3,
}

internal enum EncounterFightChoice
{
    Fight,
    Avoid,
    Pardon,
}

internal enum CampusReplyContinuation
{
    None,
    DoorEncounter,
    Encounter,
    Recruitment,
    Fight,
    Follow,
    Activity,
}

internal sealed record CampusReplyResult(CampusReplyContinuation Continuation, CampusSocialOutcome? Outcome = null, CampusEncounterRequest? Encounter = null);
internal readonly record struct CampusContestAnswer(int Choice, bool TimedOut);

internal readonly record struct CampusEncounterDecision(EncounterPartnerSelection Choice, int? Winner = null);

internal sealed class CampusConversationSession(ClassData details, CampusSocialState social, int partner)
{
    private enum EncounterContestResult
    {
        Observer = 0,
        ApproachedParticipant = 1,
        Neither = 2,
        Pardon = 3,
    }

    private const int ExploitableTraitIndex = 35;
    internal const double IncomingTimeout = 10;
    internal const int ConversationInterventionResponseRow = 351;
    internal const int DeafInterruptionTrait = 34;
    private const int LoveAxis = 0;
    private const int LikeAxis = 1;
    private const int GustReactionRelationshipLevel = 2;
    private const int GustChance = 10;
    private const int GustDrawRange = 100;
    private const int GustDelayChoices = 1001;
    private const int GustMinimumDelayMilliseconds = 1000;
    private const double GustMillisecondsPerSecond = 1000;
    private const double ContestChoiceTimeout = 10;
    private const int ManualContestDecisionMinimumMilliseconds = 1000;
    private const int ManualContestDecisionDelayChoices = 1001;
    private const double ManualContestMillisecondsPerSecond = 1000;
    private readonly CampusConversationActions _actions = new(social);
    private bool _publishedDialogue;
    private bool _manualTerminalCompleted;
    private int? _playerTarget;
    private CampusResponse? _playerChoice;
    private AauPlayerChoice? _modulePlayerChoice;
    private double _incomingElapsed;
    private int _defaultIncomingAnswer;
    private int _contestDefaultChoice;
    private int? _pendingContestChoice;
    private double _contestChoiceElapsed;
    private double? _gustDelay;
    private double _gustElapsed;
    private bool? _moduleGust;

    internal int Partner { get; set; } = partner;
    internal int Action
    {
        get; set;
    }
    internal int? Subject
    {
        get; set;
    }
    internal int? MeetingRoom
    {
        get; set;
    }
    internal CampusDeferredCommand? DisplacedCommand
    {
        get; set;
    }
    internal CampusSocialOutcome? Outcome
    {
        get; set;
    }
    internal CampusSocialOutcome? OrdinaryConversation
    {
        get; set;
    }
    internal bool Incoming
    {
        get; set;
    }
    internal int? PendingIncomingAnswer
    {
        get; set;
    }
    internal CampusConversationContestResult ManualContestResult
    {
        get; private set;
    }
    internal int PlayerTarget => _playerTarget ?? Partner;
    internal int? InterruptedPartner
    {
        get; private set;
    }
    internal int? ResolvedInterruptionPartner
    {
        get; private set;
    }
    internal CampusEncounterRequest? InterruptedEncounter
    {
        get; private set;
    }
    internal CampusManualIntervention? ManualIntervention
    {
        get; private set;
    }
    internal bool CanPardon => social.HasTrait(details.PlayerSeat, DeafInterruptionTrait);

    internal void SetPlayerTarget(int seat)
    {
        _playerTarget = seat;
    }

    internal bool CanChoose(int action, int? subject, CampusConversationContext context)
    {
        return _actions.CanChoose(new((CampusAction)action, details.PlayerSeat, Partner, subject), WithPendingState(context));
    }

    internal void ResolvePlayer(CampusConversationContext context, Action<CampusSocialOutcome> beforeEffects)
    {
        Outcome = _actions.ResolvePlayer(new((CampusAction)Action, details.PlayerSeat, Partner, Subject), WithPendingState(context), beforeEffects);
    }

    internal CampusResponse ChooseIncomingReply(CampusResponse response, Func<bool> readEncounterAiEnabled)
    {
        var modules = social.Modules;
        var request = new CampusConversationRequest((CampusAction)Action, Partner, details.PlayerSeat, Subject);
        var pending = modules?.BeginPlayerResponse(request, response);
        bool autoAccept = Action == (int)CampusAction.ForceEncounter && readEncounterAiEnabled() && social.HasTrait(details.PlayerSeat, ExploitableTraitIndex);
        var choice = autoAccept ? CampusResponse.Accepted : response;
        if (pending is null)
        {
            RecordPlayerChoice(choice);

            return choice;
        }

        var scripted = modules!.CompletePlayerResponse(pending, choice, allowNormal: !autoAccept);
        _playerChoice = scripted.Response;
        _modulePlayerChoice = scripted.NativeChoice;

        return scripted.Response;
    }

    internal void RecordPlayerChoice(CampusResponse response)
    {
        _playerChoice = response;
        _modulePlayerChoice = null;
    }

    internal int? TickIncoming(double delta)
    {
        _incomingElapsed += delta;

        // 458D70 resolves an expired prompt before a choice from the same frame.
        return _incomingElapsed >= IncomingTimeout ? _defaultIncomingAnswer : PendingIncomingAnswer;
    }

    internal void ResetIncomingTimer()
    {
        _incomingElapsed = 0;
        _defaultIncomingAnswer = (int)(CanPardon ? CampusResponse.Pardon : CampusResponse.Refused);
    }

    internal void BeginContestChoice(bool fight)
    {
        _contestChoiceElapsed = 0;
        _contestDefaultChoice = fight
            ? (int)(CanPardon ? EncounterFightChoice.Pardon : EncounterFightChoice.Avoid)
            : (int)(CanPardon ? EncounterPartnerSelection.Pardon : EncounterPartnerSelection.Neither);
    }

    internal void QueueContestChoice(int choice)
    {
        _pendingContestChoice ??= choice;
    }

    internal CampusContestAnswer? TickContestChoice(double delta)
    {
        _contestChoiceElapsed += delta;
        bool timedOut = _contestChoiceElapsed >= ContestChoiceTimeout;
        if ((timedOut ? _contestDefaultChoice : _pendingContestChoice) is not { } choice)
            return null;

        _pendingContestChoice = null;
        return new(choice, timedOut);
    }

    internal int ThirdContestChoice(bool fight)
    {
        return fight ? (int)EncounterFightChoice.Pardon :
            (int)(CanPardon && Action != (int)CampusAction.ContestConversation ? EncounterPartnerSelection.Pardon : EncounterPartnerSelection.Neither);
    }

    internal static double DrawManualContestDecisionDelay()
    {
        // 44FB60 seeds this once per conversation for the NPC decision at 44D210.
        return (ManualContestDecisionMinimumMilliseconds + CampusSocialState.Draw() % ManualContestDecisionDelayChoices) / ManualContestMillisecondsPerSecond;
    }

    internal CampusResponse ResolveManualContestChallenge()
    {
        var response = social.ResolveManualContestChallenge(ManualIntervention!, CampusSocialState.Draw);
        if (response == CampusResponse.Refused)
            ManualContestResult = CampusConversationContestResult.ChallengeAvoided;

        return response;
    }

    internal bool SetManualContestChallengeAnswer(EncounterFightChoice choice)
    {
        if (choice == EncounterFightChoice.Fight)
            return false;

        ManualContestResult = choice switch
        {
            EncounterFightChoice.Avoid => CampusConversationContestResult.ChallengeAvoided,
            EncounterFightChoice.Pardon => CampusConversationContestResult.Neither,
            _ => throw new ArgumentOutOfRangeException(nameof(choice)),
        };

        return true;
    }

    internal int? DecideManualContest(EncounterPartnerSelection? selection)
    {
        var task = ManualIntervention!;
        ManualContestResult = selection switch
        {
            null => social.SelectManualContestResult(task, CampusSocialState.Draw),
            EncounterPartnerSelection.ApproachedParticipant => CampusConversationContestResult.ApproachedParticipant,
            EncounterPartnerSelection.Observer => CampusConversationContestResult.Observer,
            EncounterPartnerSelection.Neither => CampusConversationContestResult.Neither,
            EncounterPartnerSelection.Pardon => CampusConversationContestResult.Pardon,
            _ => throw new ArgumentOutOfRangeException(nameof(selection)),
        };
        int? winner = ManualContestResult switch
        {
            CampusConversationContestResult.ApproachedParticipant => task.Selected,
            CampusConversationContestResult.Observer => task.Observer,
            CampusConversationContestResult.Neither or CampusConversationContestResult.Pardon or CampusConversationContestResult.Unresolved => null,
            _ => throw new InvalidOperationException(),
        };
        social.RecordManualContestDecision(task, winner);

        return winner;
    }

    internal bool CompleteManualContest()
    {
        return social.CompleteManualContest(ManualIntervention!, ManualContestResult, CampusSocialState.Draw);
    }

    internal CampusConversationReservation Reservation(bool encounterInterruption, bool publicSlap, bool promisedDate)
    {
        int action = encounterInterruption || InterruptedEncounter is not null ? Action :
            ManualIntervention?.ActionId ?? (publicSlap || Incoming || promisedDate ? Action : Outcome?.Action ?? (int)CampusAction.None);

        return new(Partner, action, InterruptedPartner, SimulationParticipants)
        {
            Intervention = ManualIntervention
        };
    }

    private IEnumerable<int> SimulationParticipants
    {
        get
        {
            yield return Partner;
            if (ManualIntervention is { } intervention)
            {
                if (intervention.ActionId == (int)CampusAction.ContestConversation)
                    yield return intervention.Observer;
                else
                    yield return intervention.Selected == details.PlayerSeat ? intervention.OtherSeat : intervention.Selected;

                yield break;
            }

            if (InterruptedPartner is { } interruptedPartnerSeat)
                yield return interruptedPartnerSeat;
        }
    }

    // 470E10 filters invitation and romance widgets using the period and relationship state.
    internal bool ActionVisible(int actionId, CampusPeriod period)
    {
        switch (actionId)
        {
            case (int)CampusAction.GoToClass:
                return period == CampusPeriod.BeforeClass;
            case (int)CampusAction.HaveLunch:
                return period == CampusPeriod.Lunch;
            case (int)CampusAction.TakeRest:
                return period == CampusPeriod.BeforeClubs;
            case (int)CampusAction.GoHome:
                return period == CampusPeriod.Evening;
            case (int)CampusAction.StudyAtHome:
                return period == CampusPeriod.Evening || period == CampusPeriod.BeforeClass && details.Weekday == DayOfWeek.Sunday;
            case >= (int)CampusAction.RecruitToClub and <= (int)CampusAction.BreakUp:
                return social.IsRomanceChoiceVisible(
                    actionId,
                    details.PlayerSeat,
                    Partner,
                    details.Weekday);
            default:
                return true;
        }
    }

    internal void BeginIncoming(int room)
    {
        if (CampusSocialState.IsForcedConversation(Action))
            social.BeginManualForcedConversation(Action, Partner, details.PlayerSeat);
        else if (Action != (int)CampusAction.NeverMind)
            TryArmGust(room);
    }

    internal int BeginThreeCharacterEncounter(CampusEncounterInterruption task, int room, Action<CampusThreeCharacterEncounter>? begin)
    {
        int additional = task.ObserverSeat == details.PlayerSeat ? task.OtherSeat : task.ObserverSeat;
        var encounter = new CampusThreeCharacterEncounter(details.PlayerSeat, task.TargetSeat, additional, room);
        begin?.Invoke(encounter);
        social.CompleteThreeCharacterEncounter(encounter);
        Action = (int)CampusAction.ThreeCharacterEncounter;

        return additional;
    }

    internal CampusReplyResult ResolveReplyContinuation(int room, CampusEncounterRequest? doorEncounter)
    {
        if (doorEncounter is not null)
            return new(CampusReplyContinuation.DoorEncounter, Encounter: doorEncounter);

        if (Outcome is { } existing && social.GetEncounterRequest(existing, room) is { } encounter)
            return new(CampusReplyContinuation.Encounter, Encounter: encounter);

        if (Outcome is not { Response: (int)CampusResponse.Accepted } accepted)
            return new(CampusReplyContinuation.None);

        var continuation = accepted.Action switch
        {
            (int)CampusAction.RecruitToClub => CampusReplyContinuation.Recruitment,
            (int)CampusAction.Fight => CampusReplyContinuation.Fight,
            (int)CampusAction.FollowMe when accepted.RecipientSeat == details.PlayerSeat => CampusReplyContinuation.Follow,
            >= (int)CampusAction.Caress and <= (int)CampusAction.Touch or (int)CampusAction.RequestKiss or (int)CampusAction.RequestHug => CampusReplyContinuation.None,
            _ => CampusReplyContinuation.Activity,
        };

        return new(continuation, accepted);
    }

    internal void ResolveIncoming(CampusConversationContext context, CampusResponse response, Action<CampusSocialOutcome> beforeEffects)
    {
        Outcome = _actions.ResolveIncoming(new((CampusAction)Action, Partner, details.PlayerSeat, Subject), WithPendingState(context), response, beforeEffects);
        OrdinaryConversation = Outcome;
    }

    internal void PublishDialogue(AauPlayerDialogueFrame frame)
    {
        if (social.Modules is not { ReceivesPlayerDialogue: true } modules)
            return;

        _publishedDialogue = true;
        modules.PublishPlayerDialogue(details.PlayerSeat, new(Action, Partner, Subject)
        {
            PlayerChoice = _modulePlayerChoice ?? (_playerChoice is { } choice ? AauPlayerReply.Encode(choice) : AauPlayerChoice.Unspecified),
            NpcResponse = Outcome?.Response ?? (int)CampusResponse.Refused
        }, frame);
    }

    internal void EndDialogue(int line)
    {
        if (!_publishedDialogue)
            return;

        _publishedDialogue = false;
        social.Modules?.EndPlayerConversation(details.PlayerSeat, line);
    }

    internal void EndOrdinaryConversation(int line, bool fightResult, bool encounterEnding)
    {
        if (!fightResult)
            EndDialogue(line);

        if (encounterEnding)
        {
            // 43B7B0 gives both actors a separate action for the ending dialogue.
            social.Modules?.EndConversation(details.PlayerSeat, Partner, (int)CampusAction.EncounterEnding, CampusSocialState.Draw);

            return;
        }

        if (OrdinaryConversation is { } conversation)
        {
            OrdinaryConversation = null;
            // 43D340 waits for the fight controller to finish the result dialogue.
            if (fightResult || conversation is not { Action: (int)CampusAction.Fight, Response: (int)CampusResponse.Accepted })
                social.Modules?.EndConversation(conversation.InitiatorSeat, conversation.RecipientSeat, conversation.Action, CampusSocialState.Draw);
        }

        if (fightResult)
            EndDialogue(line);
    }

    internal void CompleteManualTerminal(CampusSocialOutcome? homeContinuation, int room)
    {
        if (!TryCompleteTerminal())
            return;

        if (homeContinuation is { } home)
        {
            social.RegisterManualHomeEncounter(home);
        }
        else if (Action == (int)CampusAction.NeverMind)
        {
            int initiator = Incoming ? Partner : details.PlayerSeat;
            int recipient = Incoming ? details.PlayerSeat : Partner;
            Outcome = social.ResolveManualNeverMindConversation(initiator, recipient, CampusSocialState.Draw, room);
        }
        else if (CampusSocialState.IsForcedConversation(Action))
        {
            Outcome = social.ResolveManualForcedConversation(Action, Partner, details.PlayerSeat, CampusSocialState.Draw, subject: Subject);
            if (Action == (int)CampusAction.ForcedBreakUp)
                OrdinaryConversation = Outcome;
        }
        else if (Incoming && Outcome is { Response: (int)CampusResponse.Accepted } outcome)
        {
            switch ((CampusAction)outcome.Action)
            {
                case CampusAction.RequestKiss:
                    social.RecordManualKiss(outcome.InitiatorSeat, outcome.RecipientSeat);
                    break;
                case CampusAction.LewdReward:
                    social.ConsumeEncounterAgreements(outcome.InitiatorSeat, outcome.RecipientSeat);
                    break;
                default:
                    break;
            }
        }
    }

    internal bool TryCompleteTerminal()
    {
        if (_manualTerminalCompleted)
            return false;

        _manualTerminalCompleted = true;

        return true;
    }

    internal void SetModuleGust(bool enabled)
    {
        _moduleGust = enabled;
        _gustDelay = enabled ? 0d : null;
        _gustElapsed = 0;
    }

    internal static bool IsOutdoorWindRoom(int room)
    {
        return (CampusRoom)room is CampusRoom.MainGate or CampusRoom.BackStreet or CampusRoom.GymnasiumFront or CampusRoom.CampusRoute
            or CampusRoom.Rooftop or CampusRoom.CafeteriaFront or CampusRoom.Courtyard or CampusRoom.ThirdFloorWalkway or CampusRoom.Pool
            or CampusRoom.AthleticField or CampusRoom.BallSportsFacility or CampusRoom.MartialArtsHallBack or CampusRoom.MartialArtsHallFront or CampusRoom.Station;
    }

    internal bool TryArmGust(int room, Func<int>? readDraw = null)
    {
        var draw = readDraw ?? CampusSocialState.Draw;
        int roll = draw() % GustDrawRange;
        if (_moduleGust is { } forced)
            return forced;

        var member = details.Roster[Partner];
        int outfitSlot = social.SchoolDay?.Outfit(Partner) ?? (int)WardrobeSlot.Uniform;
        if (roll >= GustChance || Action is < (int)CampusAction.Encourage or > (int)CampusAction.GoToKaraoke || !IsOutdoorWindRoom(room) ||
            member.Gender == 0 || social.GustOccurred(Partner) || !CharacterAppearanceState.HasSkirt(member, outfitSlot))
        {
            return false;
        }

        _gustDelay = (GustMinimumDelayMilliseconds + draw() % GustDelayChoices) / GustMillisecondsPerSecond;
        _gustElapsed = 0;

        return true;
    }

    internal void CancelPendingGust()
    {
        _gustDelay = null;
    }

    internal bool AdvancePendingGust(double delta, bool incomingQuestion, bool reply, bool lineFinished)
    {
        if (!_gustDelay.HasValue || !incomingQuestion && !(_moduleGust == true && reply))
            return false;

        _gustElapsed += delta;

        return TryBeginGust(lineFinished);
    }

    internal bool TryBeginGust(bool lineFinished)
    {
        if (_gustDelay is not { } delay || _gustElapsed < delay || !lineFinished)
            return false;

        _gustDelay = null;
        _moduleGust = null;
        Action = (int)CampusAction.GustOfWind;
        social.MarkGustOccurred(Partner);

        return true;
    }

    internal CampusResponse DefaultGustResponse()
    {
        return CanPardon ? CampusResponse.Pardon : CampusResponse.Refused;
    }

    internal CampusGustAnswer ResolveGust(CampusResponse response, int room)
    {
        Outcome = social.ResolveConflict((int)CampusAction.GustOfWind, Partner, details.PlayerSeat,
            conversationRoom: room, cycleDay: details.CycleDay, playerResponse: (int)response);
        bool wantsReaction = response == CampusResponse.Accepted &&
            social.RelationshipLevel(Partner, details.PlayerSeat, LoveAxis) == GustReactionRelationshipLevel &&
            social.RelationshipLevel(Partner, details.PlayerSeat, LikeAxis) == GustReactionRelationshipLevel;

        return new(response, wantsReaction);
    }

    internal void ConfigureObservedInterruption(int secondParticipant, CampusEncounterRequest? encounter)
    {
        InterruptedPartner = secondParticipant;
        InterruptedEncounter = encounter;
        if (encounter is not null)
            Action = (int)CampusAction.EndInterruptedEncounter;
    }

    internal bool CanJoinInterruptedEncounter()
    {
        return InterruptedEncounter is not null && social.CanJoinEncounterGroup(details.PlayerSeat, Partner, InterruptedPartner!.Value);
    }

    internal IEnumerable<CampusInterruptionReply> ResolveConversationInterruption(bool contest)
    {
        int secondParticipant = InterruptedPartner!.Value;
        ResolvedInterruptionPartner = secondParticipant;
        Action = (int)(contest ? CampusAction.ContestConversation : CampusAction.ConversationIntervention);
        RecordPlayerChoice(contest ? CampusResponse.Accepted : CampusResponse.Refused);
        if (contest)
            return social.InterruptionContest(details.PlayerSeat, Partner, secondParticipant);

        var responses = social.InterruptionResponses(details.PlayerSeat, Partner, secondParticipant);

        return [new(Partner, ConversationInterventionResponseRow + responses.Selected), new(secondParticipant, ConversationInterventionResponseRow + responses.Partner)];
    }

    internal CampusEncounterInterruption PreparePlayerEncounterInterruption(int action)
    {
        ResolvedInterruptionPartner = InterruptedPartner;

        return new(details.PlayerSeat, action, Partner, InterruptedPartner!.Value);
    }

    internal CampusEncounterInterruption? ConfigureManualIntervention(CampusManualIntervention task)
    {
        ManualIntervention = task;
        Action = task.ActionId;
        if (task.ActionId != (int)CampusAction.ContestConversation)
            return null;

        // The original conversation partner stays in the first visible slot.
        Partner = task.Selected == details.PlayerSeat ? task.OtherSeat : task.Selected;
        InterruptedPartner = task.Observer;

        return new(task.Observer, task.ActionId, task.Selected, task.OtherSeat);
    }

    internal void ConfigureEncounterInterruption(CampusEncounterInterruption interruption, CampusEncounterRequest encounter)
    {
        InterruptedEncounter = encounter;
        Action = interruption.ActionId;
        var classmates = new[] { interruption.ObserverSeat, interruption.TargetSeat, interruption.OtherSeat }
            .Where(seat => seat != details.PlayerSeat).ToArray();
        Partner = classmates[0];
        InterruptedPartner = classmates[1];
    }

    internal CampusEncounterDecision SelectEncounterPartner(CampusEncounterInterruption interruption, int answer, bool firstParticipant)
    {
        if (answer >= (int)EncounterPartnerSelection.Neither)
            return new((EncounterPartnerSelection)answer);

        int chosen = firstParticipant ? Partner : InterruptedPartner!.Value;
        var selection = chosen == interruption.TargetSeat ? EncounterPartnerSelection.ApproachedParticipant : EncounterPartnerSelection.Observer;

        return new(selection, chosen);
    }

    internal CampusEncounterDecision ResolveNpcEncounterDecision(CampusEncounterInterruption interruption)
    {
        int resultCode = social.EncounterInterruptionContestResult(interruption.ObserverSeat, interruption.TargetSeat, interruption.OtherSeat);
        if (resultCode == (int)EncounterContestResult.Neither && social.HasTrait(interruption.OtherSeat, DeafInterruptionTrait))
            resultCode = (int)EncounterContestResult.Pardon;

        return (EncounterContestResult)resultCode switch
        {
            EncounterContestResult.Observer => new(EncounterPartnerSelection.Observer, interruption.ObserverSeat),
            EncounterContestResult.ApproachedParticipant => new(EncounterPartnerSelection.ApproachedParticipant, interruption.TargetSeat),
            EncounterContestResult.Neither => new(EncounterPartnerSelection.Neither),
            EncounterContestResult.Pardon => new(EncounterPartnerSelection.Pardon),
            _ => new((EncounterPartnerSelection)resultCode),
        };
    }

    internal CampusEncounterInterruptionResult ResolveEncounterInterruption(CampusEncounterInterruption task, int response, CampusEncounterDecision decision)
    {
        // 44DC90 starts another high-detail scene only when the winning pair includes the player.
        bool restart = task.ActionId == (int)CampusAction.ContestEncounter && decision.Winner is { } winner &&
            (winner == details.PlayerSeat || task.OtherSeat == details.PlayerSeat);

        return new(task, response, (int)decision.Choice, decision.Winner, restart);
    }

    private CampusConversationContext WithPendingState(CampusConversationContext context)
    {
        return context with
        {
            MeetingRoom = MeetingRoom,
            DisplacedCommand = DisplacedCommand
        };
    }
}
