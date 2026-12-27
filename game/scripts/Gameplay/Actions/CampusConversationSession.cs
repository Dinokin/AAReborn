using AAReborn.Characters;
using AAReborn.Characters.Appearance;
using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Gameplay.Modules;

namespace AAReborn.Gameplay.Actions;

internal enum EncounterPartnerSelection
{
    Unmade = -1,
    ApproachedParticipant = 0,
    Observer = 1,
    Neither = 2,
    Pardon = 3
}

internal enum EncounterFightChoice
{
    Fight,
    Avoid,
    Pardon
}

internal enum CampusReplyContinuation
{
    None,
    DoorEncounter,
    Encounter,
    Recruitment,
    Fight,
    Follow,
    Activity
}

internal sealed record CampusReplyResult(CampusReplyContinuation Continuation, CampusSocialOutcome? Outcome = null, CampusEncounterRequest? Encounter = null);
internal readonly record struct CampusActionChoice(CampusAction Action, bool TimedOut, bool HadSelection);
internal readonly record struct CampusContestAnswer(int Choice, bool TimedOut);
internal readonly record struct CampusEncounterDecision(EncounterPartnerSelection Choice, int? Winner = null);

internal sealed partial class CampusConversationSession(ClassData details, CampusSocialState social, int partner)
{
    private const int ExploitableTraitIndex = 35;
    private const double IncomingTimeout = 10;
    internal const int DeafInterruptionTrait = 34;
    private const int LoveAxis = 0;
    private const int LikeAxis = 1;
    private const int GustReactionRelationshipLevel = 2;
    private const int GustChance = 10;
    private const int GustDrawRange = 100;
    private const int GustDelayChoices = 1001;
    private const int GustMinimumDelayMilliseconds = 1000;
    private const double GustMillisecondsPerSecond = 1000;
    private const double ActionChoiceTimeoutSeconds = 60;
    private const double ContestChoiceTimeout = 10;
    private const int ManualContestDecisionMinimumMilliseconds = 1000;
    private const int ManualContestDecisionDelayChoices = 1001;
    private const double ManualContestMillisecondsPerSecond = 1000;
    private readonly CampusConversationActions _actions = new(social);
    private double _actionChoiceElapsed;
    private double _contestChoiceElapsed;
    private int _contestDefaultChoice;
    private int _defaultIncomingAnswer;
    private CampusResponse? _encounterContestNpcResponse;
    private double? _gustDelay;
    private double _gustElapsed;
    private double _incomingElapsed;
    private bool _manualTerminalCompleted;
    private CampusAction? _pendingActionChoice;
    private int? _pendingContestChoice;
    private int? _pendingIncomingAnswer;
    private int _playerAnswer = -1;
    private int _selectedAction = (int)CampusAction.None;
    private int _talkLine;
    private bool _talkStarted;

    private AauPlayerTalkState _talkState;

    internal int Partner { get; private set; } = partner;
    internal int Action { get; private set; }
    internal int? Subject { get; private set; }
    internal int? MeetingRoom { get; private set; }
    internal bool GustReaction { get; private set; }
    internal CampusDeferredCommand? DisplacedCommand { get; private set; }
    internal CampusSocialOutcome? Outcome { get; private set; }
    internal int? ModuleRouteFlags { get; set; }
    private AauConversationActors? ModuleActors { get; set; }
    internal bool Incoming { get; private set; }
    private CampusConversationContestResult ManualContestResult { get; set; }
    internal int? InterruptedPartner { get; private set; }
    internal int? ResolvedInterruptionPartner { get; private set; }
    internal CampusEncounterRequest? InterruptedEncounter { get; private set; }
    internal CampusManualIntervention? ManualIntervention { get; private set; }
    internal bool CanPardon => social.HasTrait(details.PlayerSeat, DeafInterruptionTrait);

    private int? AdditionalParticipant()
    {
        if (ManualIntervention is not { } intervention)
            return InterruptedPartner;

        if (intervention.ActionId == (int)CampusAction.ContestConversation)
            return intervention.Observer;

        return intervention.Selected == details.PlayerSeat ? intervention.OtherSeat : intervention.Selected;
    }

    internal AauConversationActors SetModuleActor(bool first, AauModuleSession.ModuleActorIdentity? actor)
    {
        ModuleActors = first ? new AauConversationActors(actor, ModuleActors?.Second) : new AauConversationActors(ModuleActors?.First, actor);

        return ModuleActors;
    }

    internal void BeginTalk()
    {
        _talkStarted = true;
        social.Modules?.BeginPlayerTalk(this);
    }

    private void ObserveTalk(AauPlayerTalkState state, int line)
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

    private void FinishIncomingTalk()
    {
        ObserveTalk(AauPlayerTalkState.Finished, _talkLine);
    }

    internal void SelectTalkAction(int action, int? subject, int? meetingRoom)
    {
        Action = action;
        MeetingRoom = meetingRoom;
        Subject = subject;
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

        int action = Outcome?.Action ?? TalkFrame().Action;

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
        int currentAction = Incoming || Action != (int)CampusAction.Encourage || _selectedAction != (int)CampusAction.None || Outcome is not null ? Action : (int)CampusAction.None;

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

    internal static bool NeedsSubject(int action) => action is >= (int)CampusAction.SpreadGoodRumor and <= (int)CampusAction.AskAboutLove or (int)CampusAction.AskToIgnore;

    internal bool ActionAvailable(int action, CampusConversationContext context, bool canDisplayMap)
    {
        if (!NeedsSubject(action))
            return CanChoose(action, null, context, canDisplayMap);

        foreach (int seat in details.Roster.Keys)
        {
            if (CanChoose(action, seat, context, canDisplayMap))
                return true;
        }

        return false;
    }

    internal bool CanChoose(int action, int? subject, CampusConversationContext context, bool canDisplayMap)
    {
        switch ((CampusAction)action)
        {
            case CampusAction.NeverMind:
                return true;
            case CampusAction.MeetLater when !canDisplayMap:
                return false;
            default:
                return _actions.CanChoose(new CampusConversationRequest((CampusAction)action, details.PlayerSeat, Partner, subject), WithPendingState(context));
        }
    }

    internal CampusConversationLine[] ResolvePlayer(CampusConversationContext context, CampusConversationLines lines, Action<CampusSocialOutcome> resolved)
    {
        CampusConversationLine[]? reply = null;
        Outcome = _actions.ResolvePlayer(new CampusConversationRequest((CampusAction)Action, details.PlayerSeat, Partner, Subject), WithPendingState(context), SelectReply);

        if (Outcome is not null)
            resolved(Outcome);

        return reply ?? lines.Reply(Action, Partner, details.PlayerSeat, Subject, Outcome?.Response ?? (int)CampusResponse.Refused, Outcome?.Score ?? 0, Outcome);

        void SelectReply(CampusSocialOutcome outcome)
        {
            reply = lines.Reply(Action, Partner, details.PlayerSeat, Subject, outcome.Response, outcome.Score, outcome);
        }
    }

    internal CampusResponse ChooseIncomingReply(CampusResponse response, Func<bool> readEncounterAiEnabled)
    {
        var choice = (int)NativeAnswer(response);
        AauModuleSession? modules = social.Modules;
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

    internal void QueueActionChoice(CampusAction action)
    {
        _pendingActionChoice ??= action;
    }

    internal CampusActionChoice? TickActionChoice(double delta)
    {
        _actionChoiceElapsed += delta;
        CampusAction? selection = _pendingActionChoice;
        _pendingActionChoice = null;

        // 45AE80 gives the timeout priority over an action selected in the same update.
        if (_actionChoiceElapsed >= ActionChoiceTimeoutSeconds)
            return new CampusActionChoice(CampusAction.NeverMind, true, selection.HasValue);

        return selection is { } action ? new CampusActionChoice(action, false, true) : null;
    }

    internal void QueueIncomingAnswer(CampusResponse response)
    {
        _pendingIncomingAnswer ??= (int)response;
    }

    internal int? TickIncoming(double delta)
    {
        _incomingElapsed += delta;

        // 458D70 resolves an expired prompt before a choice from the same frame.
        return _incomingElapsed >= IncomingTimeout ? _defaultIncomingAnswer : _pendingIncomingAnswer;
    }

    internal void ResetIncomingTimer()
    {
        _incomingElapsed = 0;
        _defaultIncomingAnswer = (int)(CanPardon ? CampusResponse.Pardon : CampusResponse.Refused);
    }

    internal void BeginContestChoice(bool fight)
    {
        ObserveTalk(InterruptionTalkState, 0);
        _contestChoiceElapsed = 0;
        _contestDefaultChoice = fight ? (int)(CanPardon ? EncounterFightChoice.Pardon : EncounterFightChoice.Avoid) : (int)(CanPardon ? EncounterPartnerSelection.Pardon : EncounterPartnerSelection.Neither);
    }

    internal bool SubmitContestChoice(int choice)
    {
        // Conversation contests wait for the timer tick. Encounter choices take effect on press.
        if (Action != (int)CampusAction.ContestConversation)
            return true;

        _pendingContestChoice ??= choice;

        return false;
    }

    internal CampusContestAnswer? TickContestChoice(double delta)
    {
        _contestChoiceElapsed += delta;
        bool timedOut = _contestChoiceElapsed >= ContestChoiceTimeout;

        if ((timedOut ? _contestDefaultChoice : _pendingContestChoice) is not { } choice)
            return null;

        _pendingContestChoice = null;

        return new CampusContestAnswer(choice, timedOut);
    }

    internal int ThirdContestChoice(bool fight) => fight ? (int)EncounterFightChoice.Pardon : (int)(CanPardon && Action != (int)CampusAction.ContestConversation ? EncounterPartnerSelection.Pardon : EncounterPartnerSelection.Neither);

    private CampusResponse ResolveManualContestChallenge()
    {
        CampusResponse response = social.ResolveManualContestChallenge(ManualIntervention!, CampusRandom.Draw);

        if (response == CampusResponse.Refused)
            ManualContestResult = CampusConversationContestResult.ChallengeAvoided;

        return response;
    }

    private bool SetManualContestChallengeAnswer(EncounterFightChoice choice)
    {
        if (choice == EncounterFightChoice.Fight)
            return false;

        ManualContestResult = choice switch
        {
            EncounterFightChoice.Avoid => CampusConversationContestResult.ChallengeAvoided,
            EncounterFightChoice.Pardon => CampusConversationContestResult.Neither,
            _ => throw new ArgumentOutOfRangeException(nameof(choice))
        };

        return true;
    }

    private int? DecideManualContest(EncounterPartnerSelection? selection)
    {
        CampusManualIntervention task = ManualIntervention!;

        ManualContestResult = selection switch
        {
            null => social.SelectManualContestResult(task, CampusRandom.Draw),
            EncounterPartnerSelection.ApproachedParticipant => CampusConversationContestResult.ApproachedParticipant,
            EncounterPartnerSelection.Observer => CampusConversationContestResult.Observer,
            EncounterPartnerSelection.Neither => CampusConversationContestResult.Neither,
            EncounterPartnerSelection.Pardon => CampusConversationContestResult.Pardon,
            _ => throw new ArgumentOutOfRangeException(nameof(selection))
        };

        int? winner = ManualContestResult switch
        {
            CampusConversationContestResult.ApproachedParticipant => task.Selected,
            CampusConversationContestResult.Observer => task.Observer,
            CampusConversationContestResult.Neither or CampusConversationContestResult.Pardon or CampusConversationContestResult.Unresolved => null,
            _ => throw new InvalidOperationException()
        };

        social.RecordManualContestDecision(task, winner);

        return winner;
    }

    internal bool CompleteManualContest() => social.CompleteManualContest(ManualIntervention!, ManualContestResult, CampusRandom.Draw);

    internal CampusConversationReservation Reservation(bool promisedDate)
    {
        int action = EncounterInterruption is not null || InterruptedEncounter is not null ? Action : ManualIntervention?.ActionId ?? (PublicSlap || Incoming || promisedDate ? Action : Outcome?.Action ?? (int)CampusAction.None);

        return new CampusConversationReservation(Partner, action, InterruptedPartner, AdditionalParticipant())
        {
            Intervention = ManualIntervention
        };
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

    internal void ConfigureIncoming(NpcPlan proposal, int initiator)
    {
        Incoming = true;
        Action = proposal.Action;
        Partner = initiator;
        Subject = proposal.AboutSeat;
        MeetingRoom = proposal.OrderRoom;
        DisplacedCommand = proposal.DisplacedCommand;
    }

    internal CampusConversationLine[] BeginIncoming(int room, CampusConversationLines lines)
    {
        InitializeConversationContact(Partner, details.PlayerSeat, room);

        if (CampusSocialState.IsForcedConversation(Action))
            social.BeginManualForcedConversation(Action, Partner, details.PlayerSeat);
        else if (Action != (int)CampusAction.NeverMind)
            TryArmGust(room);

        return lines.Opening(Action, Partner, details.PlayerSeat, Subject);
    }

    internal bool FinishIncoming(bool reply, int room)
    {
        CancelPendingGust();

        if (reply)
            FinishIncomingTalk();
        else if (Action != (int)CampusAction.NeverMind && !CampusSocialState.IsForcedConversation(Action))
            return false;

        CompleteManualTerminal(null, room);

        return true;
    }

    private int BeginThreeCharacterEncounter(CampusEncounterInterruption task, Action<CampusThreeCharacterEncounter>? begin)
    {
        int additional = task.ObserverSeat == details.PlayerSeat ? task.OtherSeat : task.ObserverSeat;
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
                doorEncounter = doorEncounter with
                {
                    ModuleRoute = social.BindModuleEncounterRoute(doorEncounter.InitiatorSeat, doorEncounter.RecipientSeat, flags)
                };

            CampusEncounterRequest destination = social.Modules?.SelectPlayerEncounterTarget(doorEncounter, details.PlayerSeat) ?? doorEncounter;

            return new CampusReplyResult(CampusReplyContinuation.DoorEncounter, Encounter: destination);
        }

        if (Outcome is { } existing && social.GetEncounterRequest(existing, room) is { } encounter)
            return new CampusReplyResult(CampusReplyContinuation.Encounter, Encounter: social.Modules?.SelectPlayerEncounterTarget(encounter, details.PlayerSeat) ?? encounter);

        if (Outcome is not { Response: (int)CampusResponse.Accepted } accepted)
            return new CampusReplyResult(CampusReplyContinuation.None);

        CampusReplyContinuation continuation = accepted.Action switch
        {
            (int)CampusAction.RecruitToClub => CampusReplyContinuation.Recruitment,
            (int)CampusAction.Fight => CampusReplyContinuation.Fight,
            (int)CampusAction.FollowMe when accepted.RecipientSeat == details.PlayerSeat => CampusReplyContinuation.Follow,
            >= (int)CampusAction.Caress and <= (int)CampusAction.Touch or (int)CampusAction.RequestKiss or (int)CampusAction.RequestHug => CampusReplyContinuation.None,
            _ => CampusReplyContinuation.Activity
        };

        return new CampusReplyResult(continuation, accepted);
    }

    internal CampusConversationLine[]? ResolveIncoming(CampusConversationContext context, CampusResponse response, CampusConversationLines lines, Action<CampusSocialOutcome>? beforeEffects)
    {
        Outcome = _actions.ResolveIncoming(new CampusConversationRequest((CampusAction)Action, Partner, details.PlayerSeat, Subject), WithPendingState(context), response, beforeEffects);

        // 458D70 switches to the fight controller on acceptance.
        if (Action == (int)CampusAction.Fight && Outcome?.Response == (int)CampusResponse.Accepted)
            return null;

        return lines.IncomingReply(Action, Partner, Subject, (int)response, Outcome);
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
            int initiator = Incoming ? Partner : details.PlayerSeat;
            int recipient = Incoming ? details.PlayerSeat : Partner;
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

    internal static bool IsOutdoorWindRoom(int room) => (CampusRoom)room is CampusRoom.MainGate or CampusRoom.BackStreet or CampusRoom.GymnasiumFront or CampusRoom.CampusRoute or CampusRoom.Rooftop or CampusRoom.CafeteriaFront or CampusRoom.Courtyard or CampusRoom.ThirdFloorWalkway or CampusRoom.Pool or CampusRoom.AthleticField or CampusRoom.BallSportsFacility or CampusRoom.MartialArtsHallBack or CampusRoom.MartialArtsHallFront or CampusRoom.Station;

    internal bool TryArmGust(int room, Func<int>? readDraw = null)
    {
        Func<int> draw = readDraw ?? CampusRandom.Draw;
        int roll = draw() % GustDrawRange;

        RosterMember member = details.Roster[Partner];
        int outfitSlot = social.SchoolDay?.Outfit(Partner) ?? (int)WardrobeSlot.Uniform;

        if (roll >= GustChance || Action is < (int)CampusAction.Encourage or > (int)CampusAction.GoToKaraoke || !IsOutdoorWindRoom(room) || member.Gender == 0 || social.GustOccurred(Partner) || !CharacterAppearanceState.HasSkirt(member, outfitSlot))
            return false;

        _gustDelay = (GustMinimumDelayMilliseconds + draw() % GustDelayChoices) / GustMillisecondsPerSecond;
        _gustElapsed = 0;

        return true;
    }

    internal void CancelPendingGust()
    {
        _gustDelay = null;
    }

    internal bool AdvancePendingGust(double delta, bool lineFinished)
    {
        if (!_gustDelay.HasValue)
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

    internal void BeginGustChoice()
    {
        ObserveTalk(AauPlayerTalkState.Reply, 0);
        _gustElapsed = 0;
    }

    internal CampusResponse? TickGustChoice(double delta)
    {
        _gustElapsed += delta;

        if (_gustElapsed < IncomingTimeout)
            return null;

        return CanPardon ? CampusResponse.Pardon : CampusResponse.Refused;
    }

    internal void ResolveGust(CampusResponse response, int room)
    {
        _playerAnswer = (int)NativeAnswer(response);
        Outcome = social.ResolveConflict((int)CampusAction.GustOfWind, Partner, details.PlayerSeat, conversationRoom: room, cycleDay: details.CycleDay, playerResponse: (int)response);
        GustReaction = response == CampusResponse.Accepted && social.RelationshipLevel(Partner, details.PlayerSeat, LoveAxis) == GustReactionRelationshipLevel && social.RelationshipLevel(Partner, details.PlayerSeat, LikeAxis) == GustReactionRelationshipLevel;
    }

    internal void ConfigureObservedInterruption(int secondParticipant, CampusEncounterRequest? encounter)
    {
        InterruptedPartner = secondParticipant;
        InterruptedEncounter = encounter;

        if (encounter is not null)
            Action = (int)CampusAction.EndInterruptedEncounter;
    }

    internal bool CanJoinInterruptedEncounter() => InterruptedEncounter is not null && social.CanJoinEncounterGroup(details.PlayerSeat, Partner, InterruptedPartner!.Value);

    internal void BeginObservedInterruption()
    {
        if (InterruptedEncounter is null)
            Action = (int)CampusAction.EndInterruptedConversation;

        ObserveTalk(AauPlayerTalkState.Opening, 0);
    }

    internal IEnumerable<CampusInterruptionReply> ResolveConversationInterruption(CampusAction response)
    {
        InterruptionTalkState = AauPlayerTalkState.Opening;
        int secondParticipant = InterruptedPartner!.Value;
        ResolvedInterruptionPartner = secondParticipant;
        Action = (int)response;

        if (response == CampusAction.ContestConversation)
            return social.InterruptionContest(details.PlayerSeat, Partner, secondParticipant);

        CampusInterruptionResponses responses = social.InterruptionResponses(details.PlayerSeat, Partner, secondParticipant);

        return [new CampusInterruptionReply(Partner, CampusConversationLines.ConversationInterventionResponseRow + responses.Selected), new CampusInterruptionReply(secondParticipant, CampusConversationLines.ConversationInterventionResponseRow + responses.Partner)];
    }

    internal CampusEncounterInterruption PreparePlayerEncounterInterruption(int action)
    {
        ResolvedInterruptionPartner = InterruptedPartner;

        return new CampusEncounterInterruption(details.PlayerSeat, action, Partner, InterruptedPartner!.Value);
    }

    internal void ConfigureManualIntervention(CampusManualIntervention task)
    {
        ManualIntervention = task;
        Action = task.ActionId;

        if (task.ActionId != (int)CampusAction.ContestConversation)
            return;

        // The original conversation partner stays in the first visible slot.
        Partner = task.Selected == details.PlayerSeat ? task.OtherSeat : task.Selected;
        InterruptedPartner = task.Observer;

        EncounterInterruption = new CampusEncounterInterruption(task.Observer, task.ActionId, task.Selected, task.OtherSeat);
    }

    internal void ConfigureEncounterInterruption(CampusEncounterInterruption interruption, CampusEncounterRequest encounter)
    {
        EncounterInterruption = interruption;
        InterruptedEncounter = encounter;
        Action = interruption.ActionId;

        if (Action == (int)CampusAction.ContestEncounter)
            _encounterContestNpcResponse = CampusResponse.Refused;

        int[] classmates = new[]
        {
            interruption.ObserverSeat, interruption.TargetSeat, interruption.OtherSeat
        }.Where(seat => seat != details.PlayerSeat).ToArray();

        Partner = classmates[0];
        InterruptedPartner = classmates[1];
    }

    private CampusResponse ChooseEncounterFight(EncounterFightChoice choice)
    {
        _playerAnswer = (int)choice;

        CampusResponse response = choice switch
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

    private CampusEncounterDecision SelectEncounterPartner(CampusEncounterInterruption interruption, int answer)
    {
        _playerAnswer = answer;

        if (answer >= (int)EncounterPartnerSelection.Neither)
            return new CampusEncounterDecision((EncounterPartnerSelection)answer);

        int chosen = answer == (int)EncounterPartnerSelection.ApproachedParticipant ? Partner : InterruptedPartner!.Value;
        EncounterPartnerSelection selection = chosen == interruption.TargetSeat ? EncounterPartnerSelection.ApproachedParticipant : EncounterPartnerSelection.Observer;

        return new CampusEncounterDecision(selection, chosen);
    }

    private CampusEncounterDecision ResolveNpcEncounterDecision(CampusEncounterInterruption interruption)
    {
        int resultCode = social.ContestResult(interruption.ObserverSeat, interruption.TargetSeat, interruption.OtherSeat);

        if (resultCode == (int)EncounterContestResult.Neither && social.HasTrait(interruption.OtherSeat, DeafInterruptionTrait))
            resultCode = (int)EncounterContestResult.Pardon;

        CampusEncounterDecision decision = (EncounterContestResult)resultCode switch
        {
            EncounterContestResult.Observer => new CampusEncounterDecision(EncounterPartnerSelection.Observer, interruption.ObserverSeat),
            EncounterContestResult.ApproachedParticipant => new CampusEncounterDecision(EncounterPartnerSelection.ApproachedParticipant, interruption.TargetSeat),
            EncounterContestResult.Neither => new CampusEncounterDecision(EncounterPartnerSelection.Neither),
            EncounterContestResult.Pardon => new CampusEncounterDecision(EncounterPartnerSelection.Pardon),
            _ => new CampusEncounterDecision((EncounterPartnerSelection)resultCode)
        };

        // 44D210 writes the NPC judge's selection into the same slot as the PC answer.
        _playerAnswer = (int)decision.Choice;

        return decision;
    }

    private CampusEncounterInterruptionResult ResolveEncounterInterruption(CampusEncounterInterruption task, int response, CampusEncounterDecision decision)
    {
        // 44DC90 starts another high-detail scene only when the winning pair includes the player.
        bool restart = task.ActionId == (int)CampusAction.ContestEncounter && decision.Winner is { } winner && (winner == details.PlayerSeat || task.OtherSeat == details.PlayerSeat);

        return new CampusEncounterInterruptionResult(task, response, (int)decision.Choice, decision.Winner, restart);
    }

    private CampusConversationContext WithPendingState(CampusConversationContext context) => context with
    {
        MeetingRoom = MeetingRoom,
        DisplacedCommand = DisplacedCommand
    };

    private enum EncounterContestResult
    {
        Observer = 0,
        ApproachedParticipant = 1,
        Neither = 2,
        Pardon = 3
    }

    private enum NativeConversationAnswer
    {
        Unanswered = -1,
        Yes = 0,
        No = 1,
        Pardon = 2
    }
}