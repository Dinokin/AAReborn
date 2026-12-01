using AAReborn.Characters.Appearance;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Gameplay.Modules;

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
    private bool _manualTerminalCompleted;
    private double _incomingElapsed;
    private int _defaultIncomingAnswer;
    private int _contestDefaultChoice;
    private int? _pendingContestChoice;
    private double _contestChoiceElapsed;
    private double? _gustDelay;
    private double _gustElapsed;

    private AauPlayerTalkState _talkState;
    private int _talkLine;
    private int _playerAnswer = -1;
    private CampusResponse? _encounterContestNpcResponse;
    private int _selectedAction = (int)CampusAction.None;
    private bool _talkStarted;

    internal void BeginTalk()
    {
        _talkStarted = true;
        social.Modules?.BeginPlayerTalk(this);
    }

    internal void ObserveTalk(AauPlayerTalkState state, int line)
    {
        if (social.Modules is not { } modules)
            return;

        _talkStarted = true;
        _talkState = state;
        _talkLine = line;
        modules.ObservePlayerTalk(this, details.PlayerSeat, TalkFrame());
    }

    internal void WaitForTalkChoice()
    {
        ObserveTalk(AauPlayerTalkState.Choosing, _talkLine);
    }

    internal void FinishIncomingTalk()
    {
        ObserveTalk(AauPlayerTalkState.Finished, _talkLine);
    }

    internal void SelectTalkAction()
    {
        ModuleRouteFlags = null;
        _selectedAction = Action;
        ObserveTalk(AauPlayerTalkState.Reply, _talkLine);
    }

    internal void EndTalk(bool deferFightConversationEnd = false)
    {
        if (!_talkStarted || social.Modules is not { } modules)
            return;

        _talkStarted = false;
        modules.EndPlayerTalk(this, details.PlayerSeat);
        if (deferFightConversationEnd)
            return;

        var action = Outcome?.Action ?? TalkFrame().Action;
        if (ManualIntervention is { } intervention)
        {
            modules.EndConversationPair(intervention.Observer, intervention.Selected, action);
            modules.EndConversation(intervention.OtherSeat, -1, action);
        }
        else
        {
            modules.EndConversationPair(Incoming ? Partner : details.PlayerSeat, Incoming ? details.PlayerSeat : Partner, action, this);
            if (InterruptedPartner is { } third && third != Partner && third != details.PlayerSeat)
                modules.EndConversation(third, -1, action);
        }

        if (Outcome is { Response: (int)CampusResponse.Accepted } accepted && ModuleRouteFlags is { } flags)
            accepted.ModuleRoute = social.BindModuleEncounterRoute(accepted.InitiatorSeat, accepted.RecipientSeat, flags);
    }

    private AauPlayerTalkContext TalkFrame()
    {
        var currentAction = Incoming || Action != (int)CampusAction.Encourage || _selectedAction != (int)CampusAction.None || Outcome is not null ? Action : (int)CampusAction.None;
        return new AauPlayerTalkContext(_talkState, _talkLine, currentAction)
        {
            Conversation = this,
            Actors = ModuleActors,
            AnswerAction = _selectedAction,
            NpcResponse = _encounterContestNpcResponse is { } contestResponse ? (int)contestResponse : (int)NativeAnswer(Incoming ? null : (CampusResponse?)Outcome?.Response),
            PlayerResponse = (uint)_playerAnswer < 10 ? _playerAnswer : -1,
            Answering = !Incoming && Outcome is not null
        };
    }

    internal int Partner { get; set; } = partner;
    internal int Action { get; set; }
    internal int? Subject { get; set; }
    internal int? MeetingRoom { get; set; }
    internal CampusDeferredCommand? DisplacedCommand { get; set; }
    internal CampusSocialOutcome? Outcome { get; set; }
    internal int? ModuleRouteFlags { get; set; }
    internal AauConversationActors? ModuleActors { get; set; }
    internal bool Incoming { get; set; }
    internal int? PendingIncomingAnswer { get; set; }
    internal CampusConversationContestResult ManualContestResult { get; private set; }
    internal int? InterruptedPartner { get; private set; }
    internal int? ResolvedInterruptionPartner { get; private set; }
    internal CampusEncounterRequest? InterruptedEncounter { get; private set; }
    internal CampusManualIntervention? ManualIntervention { get; private set; }
    internal bool CanPardon => social.HasTrait(details.PlayerSeat, DeafInterruptionTrait);

    internal bool CanChoose(int action, int? subject, CampusConversationContext context)
    {
        return _actions.CanChoose(new CampusConversationRequest((CampusAction)action, details.PlayerSeat, Partner, subject), WithPendingState(context));
    }

    internal void ResolvePlayer(CampusConversationContext context, Action<CampusSocialOutcome> beforeEffects)
    {
        Outcome = _actions.ResolvePlayer(new CampusConversationRequest((CampusAction)Action, details.PlayerSeat, Partner, Subject), WithPendingState(context), beforeEffects);
    }

    internal CampusResponse ChooseIncomingReply(CampusResponse response, Func<bool> readEncounterAiEnabled)
    {
        var choice = (int)NativeAnswer(response);
        var modules = social.Modules;
        AauPlayerResponseContext? reply = null;
        if (modules is not null && (modules.HasListeners(AauEventId.PlayerResponse) || modules.HasListeners(AauEventId.PlayerAfterResponse)))
        {
            _playerAnswer = choice;
            reply = new AauPlayerResponseContext(TalkFrame(), choice);
            modules.Dispatch(new AauTriggerEvent(AauEventId.PlayerResponse, details.PlayerSeat, reply));
            choice = reply.Normal;
        }

        if (Action == (int)CampusAction.ForceEncounter && readEncounterAiEnabled() && social.HasTrait(details.PlayerSeat, ExploitableTraitIndex))
            choice = (int)NativeConversationAnswer.Yes;
        if (reply is not null)
        {
            if (reply.Strong != -1)
                choice = reply.Strong;
            if (reply.Absolute != -1)
                choice = reply.Absolute;

            reply.Effective = (uint)choice < 10 ? choice : -1;
            modules!.Dispatch(new AauTriggerEvent(AauEventId.PlayerAfterResponse, details.PlayerSeat, reply));
        }

        _playerAnswer = choice;

        // 458D70 maps every other raw choice to Pardon, including module-written values.
        return (NativeConversationAnswer)choice switch
        {
            NativeConversationAnswer.Yes => CampusResponse.Accepted,
            NativeConversationAnswer.No => CampusResponse.Refused,
            _ => CampusResponse.Pardon
        };
    }

    private enum NativeConversationAnswer
    {
        Unanswered = -1,
        Yes = 0,
        No = 1,
        Pardon = 2
    }

    private static NativeConversationAnswer NativeAnswer(CampusResponse? response)
    {
        return response switch
        {
            CampusResponse.Accepted => NativeConversationAnswer.Yes,
            CampusResponse.Refused => NativeConversationAnswer.No,
            CampusResponse.Pardon => NativeConversationAnswer.Pardon,
            _ => NativeConversationAnswer.Unanswered
        };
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
        var timedOut = _contestChoiceElapsed >= ContestChoiceTimeout;
        if ((timedOut ? _contestDefaultChoice : _pendingContestChoice) is not { } choice)
            return null;

        _pendingContestChoice = null;
        return new CampusContestAnswer(choice, timedOut);
    }

    internal int ThirdContestChoice(bool fight)
    {
        return fight
            ? (int)EncounterFightChoice.Pardon
            : (int)(CanPardon && Action != (int)CampusAction.ContestConversation ? EncounterPartnerSelection.Pardon : EncounterPartnerSelection.Neither);
    }

    internal static double DrawManualContestDecisionDelay()
    {
        // 44FB60 seeds this once per conversation for the NPC decision at 44D210.
        return (ManualContestDecisionMinimumMilliseconds + CampusRandom.Draw() % ManualContestDecisionDelayChoices) / ManualContestMillisecondsPerSecond;
    }

    internal CampusResponse ResolveManualContestChallenge()
    {
        var response = social.ResolveManualContestChallenge(ManualIntervention!, CampusRandom.Draw);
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
            null => social.SelectManualContestResult(task, CampusRandom.Draw),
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
        return social.CompleteManualContest(ManualIntervention!, ManualContestResult, CampusRandom.Draw);
    }

    internal CampusConversationReservation Reservation(bool encounterInterruption, bool publicSlap, bool promisedDate)
    {
        var action = encounterInterruption || InterruptedEncounter is not null
            ? Action
            : ManualIntervention?.ActionId ?? (publicSlap || Incoming || promisedDate ? Action : Outcome?.Action ?? (int)CampusAction.None);

        return new CampusConversationReservation(Partner, action, InterruptedPartner, SimulationParticipants)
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
                return period == CampusPeriod.Evening || (period == CampusPeriod.BeforeClass && details.Weekday == DayOfWeek.Sunday);
            case >= (int)CampusAction.RecruitToClub and <= (int)CampusAction.BreakUp:
                return social.IsRomanceChoiceVisible(actionId, details.PlayerSeat, Partner, details.Weekday);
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

    internal int BeginThreeCharacterEncounter(CampusEncounterInterruption task, Action<CampusThreeCharacterEncounter>? begin)
    {
        var additional = task.ObserverSeat == details.PlayerSeat ? task.OtherSeat : task.ObserverSeat;
        var encounter = new CampusThreeCharacterEncounter(details.PlayerSeat, task.TargetSeat, additional);
        begin?.Invoke(encounter);
        social.CompleteThreeCharacterEncounter(encounter);
        Action = (int)CampusAction.ThreeCharacterEncounter;

        return additional;
    }

    internal CampusReplyResult ResolveReplyContinuation(int room, CampusEncounterRequest? doorEncounter)
    {
        if (doorEncounter is not null)
        {
            if (ModuleRouteFlags is { } flags)
                doorEncounter = doorEncounter with { ModuleRoute = social.BindModuleEncounterRoute(doorEncounter.InitiatorSeat, doorEncounter.RecipientSeat, flags) };

            var destination = social.Modules?.SelectPlayerEncounterTarget(doorEncounter, details.PlayerSeat) ?? doorEncounter;

            return new CampusReplyResult(CampusReplyContinuation.DoorEncounter, Encounter: destination);
        }

        if (Outcome is { } existing && social.GetEncounterRequest(existing, room) is { } encounter)
            return new CampusReplyResult(CampusReplyContinuation.Encounter, Encounter: social.Modules?.SelectPlayerEncounterTarget(encounter, details.PlayerSeat) ?? encounter);

        if (Outcome is not { Response: (int)CampusResponse.Accepted } accepted)
            return new CampusReplyResult(CampusReplyContinuation.None);

        var continuation = accepted.Action switch
        {
            (int)CampusAction.RecruitToClub => CampusReplyContinuation.Recruitment,
            (int)CampusAction.Fight => CampusReplyContinuation.Fight,
            (int)CampusAction.FollowMe when accepted.RecipientSeat == details.PlayerSeat => CampusReplyContinuation.Follow,
            >= (int)CampusAction.Caress and <= (int)CampusAction.Touch or (int)CampusAction.RequestKiss or (int)CampusAction.RequestHug => CampusReplyContinuation.None,
            _ => CampusReplyContinuation.Activity,
        };

        return new CampusReplyResult(continuation, accepted);
    }

    internal void ResolveIncoming(CampusConversationContext context, CampusResponse response, Action<CampusSocialOutcome> beforeEffects)
    {
        Outcome = _actions.ResolveIncoming(new CampusConversationRequest((CampusAction)Action, Partner, details.PlayerSeat, Subject), WithPendingState(context), response, beforeEffects);
    }

    internal void CompleteManualTerminal(CampusSocialOutcome? homeContinuation, int room)
    {
        if (!TryCompleteTerminal())
            return;

        if (homeContinuation != null)
        {
            social.RegisterManualHomeEncounter(homeContinuation);
        }
        else if (Action == (int)CampusAction.NeverMind)
        {
            var initiator = Incoming ? Partner : details.PlayerSeat;
            var recipient = Incoming ? details.PlayerSeat : Partner;
            Outcome = social.ResolveManualNeverMindConversation(initiator, recipient, CampusRandom.Draw, room);
        }
        else if (CampusSocialState.IsForcedConversation(Action))
        {
            Outcome = social.ResolveManualForcedConversation(Action, Partner, details.PlayerSeat, CampusRandom.Draw, Subject);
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

    internal static bool IsOutdoorWindRoom(int room)
    {
        return (CampusRoom)room is CampusRoom.MainGate or CampusRoom.BackStreet or CampusRoom.GymnasiumFront or CampusRoom.CampusRoute
            or CampusRoom.Rooftop or CampusRoom.CafeteriaFront or CampusRoom.Courtyard or CampusRoom.ThirdFloorWalkway or CampusRoom.Pool
            or CampusRoom.AthleticField or CampusRoom.BallSportsFacility or CampusRoom.MartialArtsHallBack or CampusRoom.MartialArtsHallFront or CampusRoom.Station;
    }

    internal bool TryArmGust(int room, Func<int>? readDraw = null)
    {
        var draw = readDraw ?? CampusRandom.Draw;
        var roll = draw() % GustDrawRange;

        var member = details.Roster[Partner];
        var outfitSlot = social.SchoolDay?.Outfit(Partner) ?? (int)WardrobeSlot.Uniform;
        if (roll >= GustChance || Action is < (int)CampusAction.Encourage or > (int)CampusAction.GoToKaraoke || !IsOutdoorWindRoom(room) ||
            member.Gender == 0 || social.GustOccurred(Partner) || !CharacterAppearanceState.HasSkirt(member, outfitSlot))
            return false;

        _gustDelay = (GustMinimumDelayMilliseconds + draw() % GustDelayChoices) / GustMillisecondsPerSecond;
        _gustElapsed = 0;

        return true;
    }

    internal void CancelPendingGust()
    {
        _gustDelay = null;
    }

    internal bool AdvancePendingGust(double delta, bool incomingQuestion, bool lineFinished)
    {
        if (!_gustDelay.HasValue || !incomingQuestion)
            return false;

        _gustElapsed += delta;

        return TryBeginGust(lineFinished);
    }

    internal bool TryBeginGust(bool lineFinished)
    {
        if (_gustDelay is not { } delay || _gustElapsed < delay || !lineFinished)
            return false;

        _gustDelay = null;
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
        _playerAnswer = (int)NativeAnswer(response);
        Outcome = social.ResolveConflict((int)CampusAction.GustOfWind, Partner, details.PlayerSeat, conversationRoom: room, cycleDay: details.CycleDay, playerResponse: (int)response);
        var wantsReaction = response == CampusResponse.Accepted &&
                            social.RelationshipLevel(Partner, details.PlayerSeat, LoveAxis) == GustReactionRelationshipLevel &&
                            social.RelationshipLevel(Partner, details.PlayerSeat, LikeAxis) == GustReactionRelationshipLevel;

        return new CampusGustAnswer(response, wantsReaction);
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
        var secondParticipant = InterruptedPartner!.Value;
        ResolvedInterruptionPartner = secondParticipant;
        Action = (int)(contest ? CampusAction.ContestConversation : CampusAction.ConversationIntervention);
        if (contest)
            return social.InterruptionContest(details.PlayerSeat, Partner, secondParticipant);

        var responses = social.InterruptionResponses(details.PlayerSeat, Partner, secondParticipant);

        return [new CampusInterruptionReply(Partner, ConversationInterventionResponseRow + responses.Selected), new CampusInterruptionReply(secondParticipant, ConversationInterventionResponseRow + responses.Partner)];
    }

    internal CampusEncounterInterruption PreparePlayerEncounterInterruption(int action)
    {
        ResolvedInterruptionPartner = InterruptedPartner;

        return new CampusEncounterInterruption(details.PlayerSeat, action, Partner, InterruptedPartner!.Value);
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

        return new CampusEncounterInterruption(task.Observer, task.ActionId, task.Selected, task.OtherSeat);
    }

    internal void ConfigureEncounterInterruption(CampusEncounterInterruption interruption, CampusEncounterRequest encounter)
    {
        InterruptedEncounter = encounter;
        Action = interruption.ActionId;
        if (Action == (int)CampusAction.ContestEncounter)
            _encounterContestNpcResponse = CampusResponse.Refused;

        var classmates = new[] { interruption.ObserverSeat, interruption.TargetSeat, interruption.OtherSeat }.Where(seat => seat != details.PlayerSeat).ToArray();
        Partner = classmates[0];
        InterruptedPartner = classmates[1];
    }

    internal CampusResponse ChooseEncounterFight(EncounterFightChoice choice)
    {
        _playerAnswer = (int)choice;
        var response = choice switch
        {
            EncounterFightChoice.Fight => CampusResponse.Accepted,
            EncounterFightChoice.Avoid => CampusResponse.Refused,
            EncounterFightChoice.Pardon => CampusResponse.Pardon,
            _ => CampusResponse.Pardon
        };
        // 44E630 leaves the NPC response slot at zero for a player who fights.
        if (choice != EncounterFightChoice.Fight)
            _encounterContestNpcResponse = response;

        return response;
    }

    internal void RecordNpcEncounterContestAcceptance()
    {
        _encounterContestNpcResponse = CampusResponse.Accepted;
    }

    internal CampusEncounterDecision SelectEncounterPartner(CampusEncounterInterruption interruption, int answer, bool firstParticipant)
    {
        _playerAnswer = answer;
        if (answer >= (int)EncounterPartnerSelection.Neither)
            return new CampusEncounterDecision((EncounterPartnerSelection)answer);

        var chosen = firstParticipant ? Partner : InterruptedPartner!.Value;
        var selection = chosen == interruption.TargetSeat ? EncounterPartnerSelection.ApproachedParticipant : EncounterPartnerSelection.Observer;

        return new CampusEncounterDecision(selection, chosen);
    }

    internal CampusEncounterDecision ResolveNpcEncounterDecision(CampusEncounterInterruption interruption)
    {
        var resultCode = social.ContestResult(interruption.ObserverSeat, interruption.TargetSeat, interruption.OtherSeat);
        if (resultCode == (int)EncounterContestResult.Neither && social.HasTrait(interruption.OtherSeat, DeafInterruptionTrait))
            resultCode = (int)EncounterContestResult.Pardon;

        var decision = (EncounterContestResult)resultCode switch
        {
            EncounterContestResult.Observer => new CampusEncounterDecision(EncounterPartnerSelection.Observer, interruption.ObserverSeat),
            EncounterContestResult.ApproachedParticipant => new CampusEncounterDecision(EncounterPartnerSelection.ApproachedParticipant, interruption.TargetSeat),
            EncounterContestResult.Neither => new CampusEncounterDecision(EncounterPartnerSelection.Neither),
            EncounterContestResult.Pardon => new CampusEncounterDecision(EncounterPartnerSelection.Pardon),
            _ => new CampusEncounterDecision((EncounterPartnerSelection)resultCode),
        };
        // 44D210 writes the NPC judge's selection into the same slot as the PC answer.
        _playerAnswer = (int)decision.Choice;

        return decision;
    }

    internal CampusEncounterInterruptionResult ResolveEncounterInterruption(CampusEncounterInterruption task, int response, CampusEncounterDecision decision)
    {
        // 44DC90 starts another high-detail scene only when the winning pair includes the player.
        var restart = task.ActionId == (int)CampusAction.ContestEncounter && decision.Winner is { } winner &&
                      (winner == details.PlayerSeat || task.OtherSeat == details.PlayerSeat);

        return new CampusEncounterInterruptionResult(task, response, (int)decision.Choice, decision.Winner, restart);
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
