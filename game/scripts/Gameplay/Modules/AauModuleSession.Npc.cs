using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Modules;

internal sealed record AauNpcReplyContext(int Target, int Action, int OriginalResponse, int OriginalChance) : AauEventContext
{
    internal const int Unset = -1;

    internal int NormalResponse { get; set; } = OriginalResponse;
    internal int NormalChance { get; set; } = OriginalChance;
    internal int StrongResponse { get; set; } = Unset;
    internal int StrongChance { get; set; } = Unset;
    internal int AbsoluteResponse { get; set; } = Unset;
    internal int AbsoluteChance { get; set; } = Unset;

    internal int Response => AbsoluteResponse != Unset ? AbsoluteResponse : StrongResponse != Unset ? StrongResponse : NormalResponse;

    internal int Chance
    {
        get
        {
            if (AbsoluteResponse != Unset && AbsoluteChance != Unset)
                return AbsoluteChance;

            return StrongResponse != Unset && StrongChance != Unset ? StrongChance : NormalChance;
        }
    }
}

internal sealed record AauNpcIntentContext(NpcPlan Plan) : AauEventContext
{
    internal bool Cancelled { get; set; }
}

internal sealed partial class AauModuleSession
{
    internal const int NoSeat = -1;
    private const int NoRoom = -1;
    private const int AnswerOptions = 3;
    private const int NativeNpcStatusCount = 9;

    internal bool WatchesNpcReply => HasListeners(AauEventId.NpcResponse) || HasListeners(AauEventId.NpcAfterResponse);

    internal AauNpcReplyContext BeforeNpcReply(int recipient, AauNpcReplyContext reply, Func<int> draw)
    {
        Dispatch(new AauTriggerEvent(AauEventId.NpcResponse, recipient, reply, draw));

        return reply;
    }

    internal void AfterNpcReply(int recipient, AauNpcReplyContext reply, Func<int> draw)
    {
        Dispatch(new AauTriggerEvent(AauEventId.NpcAfterResponse, recipient, reply, draw));
    }

    internal bool HasReplacementNpcPlan(int seat) => _members.GetValueOrDefault(seat)?.ForcedPlan is { ReplacesCancelledRoutine: true };

    internal NpcPlan? ConsumeForcedNpcPlan(int seat, int actorRoom)
    {
        if (!_members.TryGetValue(seat, out ModuleMember? member) || member.ForcedPlan is not { } queued)
            return null;

        member.ForcedPlan = null;

        if ((queued.Target is { } target && !IsCurrentActor(target)) || (queued.About is { } about && !IsCurrentActor(about)))
            return null;

        NpcPlan plan = queued.Plan;

        return plan.Room == NoRoom
            ? plan with
            {
                Room = actorRoom
            }
            : plan;
    }

    internal NpcPlan? ReviseNpcPlan(int seat, NpcPlan plan, int actorRoom, Func<int> draw)
    {
        AauEventId eventId = ClassifyNpcPlan(plan);

        if (!HasListeners(eventId))
            return plan;

        Guid? identity = _game.ModuleMemberAt(seat)?.CharacterId;
        bool accepted = DispatchNpcIntent(eventId, seat, plan, draw);

        if (IsClosed || _game.ModuleMemberAt(seat)?.CharacterId != identity)
            return null;

        if (accepted)
            return plan;

        // DEVIATION: the original injects forced plans on the next failed planning call. Use the cancelled plan as that failure so a queued redirect can run in the cooperative scheduler.
        if (ConsumeForcedNpcPlan(seat, actorRoom) is not { } replacement)
            return null;

        AauEventId replacementEventId = ClassifyNpcPlan(replacement);

        if (!HasListeners(replacementEventId))
            return replacement;

        return DispatchNpcIntent(replacementEventId, seat, replacement, draw) && !IsClosed && _game.ModuleMemberAt(seat)?.CharacterId == identity ? replacement : null;
    }

    private bool DispatchNpcIntent(AauEventId eventId, int seat, NpcPlan plan, Func<int> draw)
    {
        var intent = new AauNpcIntentContext(plan);
        Dispatch(new AauTriggerEvent(eventId, seat, intent, draw));

        return !intent.Cancelled;
    }

    private static AauEventId ClassifyNpcPlan(NpcPlan plan)
    {
        if (plan.Action == (int)CampusAction.None && !plan.TargetSeat.HasValue)
            return AauEventId.NpcWalkToRoom;

        if (!plan.TargetSeat.HasValue)
            return AauEventId.NpcSoloIntent;

        return plan.AboutSeat.HasValue ? AauEventId.NpcTalkAboutIntent : AauEventId.NpcTalkIntent;
    }

    private void QueueNpcPlan(Invocation invocation, int seat, NpcPlan plan)
    {
        if (!_members.TryGetValue(seat, out ModuleMember? member))
            return;

        ModuleActorIdentity? target = CurrentActor(plan.TargetSeat);
        ModuleActorIdentity? about = CurrentActor(plan.AboutSeat);

        if ((plan.TargetSeat.HasValue && target is null) || (plan.AboutSeat.HasValue && about is null))
            return;

        member.ForcedPlan = new ForcedNpcPlan(plan, target, about)
        {
            ReplacesCancelledRoutine = invocation.CancelledNpcRoutines?.Contains(new ModuleActorIdentity(seat, member.CharacterId)) == true
        };
    }

    private void CancelNpcPlan(Invocation invocation, int seat)
    {
        if (!_members.TryGetValue(seat, out ModuleMember? member))
            return;

        if (invocation.Signal.Context is AauNpcIntentContext intent)
        {
            intent.Cancelled = true;

            return;
        }

        member.ForcedPlan = null;

        if (_game.Social.ActorAt(seat) is { } actor)
        {
            if (_game.Social.ActiveAutonomy?.RequestModuleRoutineCancellation(actor) == true)
            {
                actor.NpcStatusOverride = null;
                (invocation.CancelledNpcRoutines ??= []).Add(new ModuleActorIdentity(seat, actor.CharacterId));
            }
            else
            {
                actor.NpcStatusOverride = CampusAiState.Idle;
            }
        }
    }

    private int PendingRoom(int seat) => _members.GetValueOrDefault(seat)?.NpcRoomTarget ?? _game.Social.ActiveAutonomy?.ModuleDestination(seat) ?? _game.Social.AiActivity(seat).RoomId ?? NoRoom;

    private static AauNpcReplyContext? PendingNpcReply(Invocation invocation) => invocation.Signal.Id == AauEventId.NpcResponse ? invocation.Signal.Context as AauNpcReplyContext : null;

    static partial void AddNpcOperations(Operations operations)
    {
        operations.Action(AauActionOpcode.SetNpcResponseSuccess, SetNormalResponseSuccess);
        operations.Action(AauActionOpcode.SetNpcResponseAnswer, SetNormalResponse);
        operations.Action(AauActionOpcode.SetNpcResponsePercent, SetNormalChance);
        operations.Action(AauActionOpcode.SetNpcStrongResponseSuccess, SetStrongResponseSuccess);
        operations.Action(AauActionOpcode.SetNpcResponseStrongPercent, SetStrongChance);
        operations.Action(AauActionOpcode.SetNpcAbsoluteResponseSuccess, SetAbsoluteResponseSuccess);
        operations.Action(AauActionOpcode.SetNpcResponseAbsolutePercent, SetAbsoluteChance);
        operations.Action(AauActionOpcode.NpcMoveRoom, MoveNpc);
        operations.Action(AauActionOpcode.NpcActionNoTarget, QueueSolo);
        operations.Action(AauActionOpcode.NpcTalkTo, QueueTalk);
        operations.Action(AauActionOpcode.NpcTalkToAbout, QueueTalkAbout);
        operations.Action(AauActionOpcode.NpcCancelAction, static (invocation, operands) => invocation.Session.CancelNpcPlan(invocation, operands[0].Integer));
        operations.Action(AauActionOpcode.SetNpcStatus, SetNpcStatus);
        operations.Action(AauActionOpcode.SetCharacterLocked, SetInteractionLock);
        operations.Action(AauActionOpcode.SetMasturbating, SetIdlePosePhase);
        operations.Action(AauActionOpcode.SetActionAboutRoom, SetActionRoom);
        operations.Action(AauActionOpcode.SetRoomTarget, SetNpcTargetRoom);
        operations.Expression(AauIntegerOpcode.GetNpcResponseTarget, static (invocation, _) => new AauValue((invocation.Signal.Context as AauNpcReplyContext)?.Target ?? NoSeat));
        operations.Expression(AauIntegerOpcode.GetNpcResponseConversation, static (invocation, _) => new AauValue((invocation.Signal.Context as AauNpcReplyContext)?.Action ?? (int)CampusAction.None));
        operations.Expression(AauIntegerOpcode.GetNpcResponseOriginalPercent, static (invocation, _) => new AauValue(PendingNpcReply(invocation)?.OriginalChance ?? 0));
        operations.Expression(AauIntegerOpcode.GetNpcResponseCurrentPercent, static (invocation, _) => new AauValue(PendingNpcReply(invocation)?.NormalChance ?? 0));
        operations.Expression(AauIntegerOpcode.GetNpcResponseOriginalAnswer, ReadOriginalNpcAnswer);
        operations.Expression(AauIntegerOpcode.GetNpcResponseCurrentAnswer, static (invocation, _) => new AauValue(PendingNpcReply(invocation)?.NormalResponse ?? 0));
        operations.Expression(AauIntegerOpcode.GetNpcResponseEffectivePercent, static (invocation, _) => new AauValue(CompletedReply(invocation)?.Chance ?? 0));
        operations.Expression(AauIntegerOpcode.GetNpcResponseStrongAnswerSuccess, static (invocation, _) => new AauValue(CompletedReply(invocation)?.StrongResponse ?? AauNpcReplyContext.Unset));
        operations.Expression(AauIntegerOpcode.GetNpcResponseAbsoluteAnswerSuccess, static (invocation, _) => new AauValue(CompletedReply(invocation)?.AbsoluteResponse ?? AauNpcReplyContext.Unset));
        operations.Expression(AauBooleanOpcode.GetNpcResponseOriginalAnswerSuccess, static (invocation, _) => new AauValue(PendingNpcReply(invocation)?.OriginalResponse == (int)CampusResponse.Accepted));
        operations.Expression(AauBooleanOpcode.GetNpcResponseCurrentAnswerSuccess, static (invocation, _) => new AauValue((invocation.Signal.Context as AauNpcReplyContext)?.NormalResponse == (int)CampusResponse.Accepted));
        operations.Expression(AauBooleanOpcode.GetNpcResponseEffectiveAnswerSuccess, static (invocation, _) => new AauValue(CompletedReply(invocation)?.Response == (int)CampusResponse.Accepted));
        operations.Expression(AauIntegerOpcode.GetNpcRoomTarget, ReadNpcTargetRoom);
        operations.Expression(AauIntegerOpcode.GetNpcActionId, ReadNpcEventAction);
        operations.Expression(AauIntegerOpcode.GetNpcTalkTarget, ReadNpcEventTarget);
        operations.Expression(AauIntegerOpcode.GetNpcTalkAbout, static (invocation, _) => new AauValue((invocation.Signal.Context as AauNpcIntentContext)?.Plan.AboutSeat ?? 0));
        operations.Expression(AauIntegerOpcode.GetNpcStatus, ReadNpcStatus);
        operations.Expression(AauIntegerOpcode.GetCardLocked, ReadInteractionLock);
        operations.Expression(AauIntegerOpcode.GetMasturbating, ReadIdlePosePhase);
        operations.Expression(AauIntegerOpcode.GetTarget, ReadNpcTarget);
        operations.Expression(AauIntegerOpcode.GetCurrentConvo, ReadNpcAction);
        operations.Expression(AauIntegerOpcode.GetActionAboutRoom, static (invocation, operands) => new AauValue(invocation.Session._members.GetValueOrDefault(operands[0].Integer)?.ActionAboutRoom ?? NoRoom));
    }

    private static AauNpcReplyContext? CompletedReply(Invocation invocation) => invocation.Signal.Id == AauEventId.NpcAfterResponse ? invocation.Signal.Context as AauNpcReplyContext : null;

    private static void SetNormalResponseSuccess(Invocation invocation, AauValue[] operands)
    {
        if (PendingNpcReply(invocation) is { } reply)
            reply.NormalResponse = (int)(operands[0].Boolean ? CampusResponse.Accepted : CampusResponse.Refused);
    }

    private static void SetNormalResponse(Invocation invocation, AauValue[] operands)
    {
        if (PendingNpcReply(invocation) is { } reply && operands[0].Integer >= 0)
            reply.NormalResponse = operands[0].Integer % AnswerOptions;
    }

    private static void SetNormalChance(Invocation invocation, AauValue[] operands)
    {
        if (PendingNpcReply(invocation) is { } reply)
            reply.NormalChance = operands[0].Integer;
    }

    private static void SetStrongResponseSuccess(Invocation invocation, AauValue[] operands)
    {
        if (PendingNpcReply(invocation) is { } reply)
            reply.StrongResponse = (int)(operands[0].Boolean ? CampusResponse.Accepted : CampusResponse.Refused);
    }

    private static void SetStrongChance(Invocation invocation, AauValue[] operands)
    {
        if (PendingNpcReply(invocation) is { } reply)
            reply.StrongChance = operands[0].Integer;
    }

    private static void SetAbsoluteResponseSuccess(Invocation invocation, AauValue[] operands)
    {
        if (PendingNpcReply(invocation) is { } reply)
            reply.AbsoluteResponse = (int)(operands[0].Boolean ? CampusResponse.Accepted : CampusResponse.Refused);
    }

    private static void SetAbsoluteChance(Invocation invocation, AauValue[] operands)
    {
        if (PendingNpcReply(invocation) is { } reply)
            reply.AbsoluteChance = operands[0].Integer;
    }

    private static void MoveNpc(Invocation invocation, AauValue[] operands)
    {
        if (operands[1].Integer >= 0)
            invocation.Session.QueueNpcPlan(invocation, operands[0].Integer, new NpcPlan((int)CampusAction.None, null, operands[1].Integer));
    }

    private static void QueueSolo(Invocation invocation, AauValue[] operands)
    {
        invocation.Session.QueueNpcPlan(invocation, operands[0].Integer, new NpcPlan(operands[1].Integer, null, NoRoom));
    }

    private static void QueueTalk(Invocation invocation, AauValue[] operands)
    {
        invocation.Session.QueueNpcPlan(invocation, operands[0].Integer, new NpcPlan(operands[1].Integer, operands[2].Integer, NoRoom));
    }

    private static void QueueTalkAbout(Invocation invocation, AauValue[] operands)
    {
        invocation.Session.QueueNpcPlan(invocation, operands[0].Integer, new NpcPlan(operands[1].Integer, operands[2].Integer, NoRoom, operands[3].Integer));
    }

    private static void SetNpcStatus(Invocation invocation, AauValue[] operands)
    {
        var state = (CampusAiState)(operands[1].Integer % NativeNpcStatusCount);

        if (Enum.IsDefined(state) && invocation.Session._game.Social.ActorAt(operands[0].Integer) is { } actor)
        {
            invocation.Session.TrackEncounterActivity(actor);
            actor.NpcStatusOverride = state;
        }
    }

    private static void SetInteractionLock(Invocation invocation, AauValue[] operands)
    {
        int seat = operands[0].Integer;
        AauModuleSession session = invocation.Session;

        if (session._game.Social.ActorAt(seat) is not { } actor)
            return;

        session.TrackEncounterActivity(actor);
        actor.NpcInteractionLock = unchecked((byte)operands[1].Integer);
    }

    private static AauValue ReadInteractionLock(Invocation invocation, AauValue[] operands) => new((int?)invocation.Session._game.Social.ActorAt(operands[0].Integer)?.NpcInteractionLock ?? NoSeat);

    private static void SetIdlePosePhase(Invocation invocation, AauValue[] operands)
    {
        int seat = operands[0].Integer;
        CampusSocialState social = invocation.Session._game.Social;

        if ((uint)seat >= GameSession.SeatCount || social.ActorAt(seat) is not { } actor)
            return;

        var phase = (IdleGreetingPhase)operands[1].Integer;
        // DEVIATION: the original only writes the idle phase; now the idle controller applies it at the next available idle update. Reason: start the matching pose without interrupting travel or contact.
        actor.RequestedIdlePose = phase == social.AiActivity(seat).IdlePosePhase ? null : phase;
    }

    private static AauValue ReadIdlePosePhase(Invocation invocation, AauValue[] operands)
    {
        int seat = operands[0].Integer;

        if ((uint)seat >= GameSession.SeatCount)
            return new AauValue((int)IdleGreetingPhase.None);

        CampusSocialState social = invocation.Session._game.Social;

        return social.ActorAt(seat) is { } actor ? new AauValue((int)(actor.RequestedIdlePose ?? social.AiActivity(seat).IdlePosePhase)) : new AauValue(false);
    }

    private static void SetActionRoom(Invocation invocation, AauValue[] operands)
    {
        if (invocation.Session._members.TryGetValue(operands[0].Integer, out ModuleMember? member))
            member.ActionAboutRoom = operands[1].Integer;
    }

    private static void SetNpcTargetRoom(Invocation invocation, AauValue[] operands)
    {
        if (invocation.Session._members.TryGetValue(operands[0].Integer, out ModuleMember? member))
            member.NpcRoomTarget = operands[1].Integer;
    }

    private static AauValue ReadNpcTargetRoom(Invocation invocation, AauValue[] _)
    {
        return invocation.Signal.Context switch
        {
            AauNpcIntentContext intent when invocation.Signal.Id is AauEventId.NpcWalkToRoom or AauEventId.NpcSoloIntent => new AauValue(intent.Plan.Room),
            AauNpcIntentContext or AauNpcReplyContext or AauPlayerResponseContext => new AauValue(invocation.Session.PendingRoom(invocation.Signal.Seat)),
            _ => new AauValue(0)
        };
    }

    private static AauValue ReadOriginalNpcAnswer(Invocation invocation, AauValue[] _) =>
        // The original integer-table entry advertises Boolean while returning the raw answer inside NPC Response.
        PendingNpcReply(invocation) is { } reply ? new AauValue(reply.OriginalResponse) : new AauValue(false);

    private static AauValue ReadNpcEventAction(Invocation invocation, AauValue[] _)
    {
        return new AauValue(invocation.Signal.Context switch
        {
            AauNpcIntentContext intent when invocation.Signal.Id != AauEventId.NpcWalkToRoom => intent.Plan.Action,
            AauPlayerTalkContext talk => talk.Action,
            AauConversationEndContext conversation => conversation.Action,
            _ => 0
        });
    }

    private static AauValue ReadNpcEventTarget(Invocation invocation, AauValue[] _)
    {
        return new AauValue(invocation.Signal.Context switch
        {
            AauNpcIntentContext intent => intent.Plan.TargetSeat ?? 0,
            AauConversationEndContext conversation => conversation.Target,
            _ => 0
        });
    }

    private static AauValue ReadNpcStatus(Invocation invocation, AauValue[] operands)
    {
        CampusSocialState social = invocation.Session._game.Social;
        int seat = operands[0].Integer;

        if (social.ActorAt(seat) is not { } actor)
            return new AauValue(NoSeat);

        if (actor.NpcStatusOverride is { } status)
            return new AauValue((int)status);

        return new AauValue(invocation.CancelledNpcRoutines?.Contains(new ModuleActorIdentity(seat, actor.CharacterId)) == true ? (int)CampusAiState.Idle : social.AiActivity(seat).AiState);
    }

    private static AauValue ReadNpcTarget(Invocation invocation, AauValue[] operands) => new(invocation.Session._game.Social.AiActivity(operands[0].Integer).ControllerTargetSeat ?? NoSeat);

    private static AauValue ReadNpcAction(Invocation invocation, AauValue[] operands) => new(invocation.Session._game.Social.AiActivity(operands[0].Integer).ActionId);

    internal sealed record ForcedNpcPlan(NpcPlan Plan, ModuleActorIdentity? Target, ModuleActorIdentity? About)
    {
        internal bool ReplacesCancelledRoutine { get; init; }
    }
}