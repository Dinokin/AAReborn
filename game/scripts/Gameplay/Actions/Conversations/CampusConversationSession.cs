using AAReborn.Gameplay.Actions.Dialogue;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Actions.Conversations;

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

internal sealed partial class CampusConversationSession(ClassData details, CampusSocialState social, int partner)
{
    private const double IncomingTimeout = 10;

    internal const int DeafInterruptionTrait = 34;

    private const double ActionChoiceTimeoutSeconds = 60;
    private readonly CampusConversationActions _actions = new(social);
    private double _actionChoiceElapsed;
    private int _defaultIncomingAnswer;
    private double _incomingElapsed;
    private bool _manualTerminalCompleted;
    private CampusAction? _pendingActionChoice;
    private int? _pendingIncomingAnswer;

    internal int Partner { get; private set; } = partner;
    internal int Action { get; private set; }
    internal int? Subject { get; private set; }
    internal int? MeetingRoom { get; private set; }
    internal CampusDeferredCommand? DisplacedCommand { get; private set; }
    internal CampusSocialOutcome? Outcome { get; private set; }
    internal bool Incoming { get; private set; }

    internal bool CanPardon => social.HasTrait(details.PlayerSeat, DeafInterruptionTrait);

    private int? AdditionalParticipant()
    {
        if (ManualIntervention is not { } intervention)
            return InterruptedPartner;

        if (intervention.ActionId == (int)CampusAction.ContestConversation)
            return intervention.Observer;

        return intervention.Selected == details.PlayerSeat ? intervention.OtherSeat : intervention.Selected;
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

    private CampusConversationContext WithPendingState(CampusConversationContext context) => context with
    {
        MeetingRoom = MeetingRoom,
        DisplacedCommand = DisplacedCommand
    };
}