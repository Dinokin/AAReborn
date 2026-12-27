using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Modules.Triggers;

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

internal sealed partial class AauModuleSession
{
    private const int AnswerOptions = 3;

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

    private static AauNpcReplyContext? PendingNpcReply(Invocation invocation) => invocation.Signal.Id == AauEventId.NpcResponse ? invocation.Signal.Context as AauNpcReplyContext : null;

    private static void AddNpcReplyActions(Operations operations)
    {
        operations.Action(AauActionOpcode.SetNpcResponseSuccess, SetNormalResponseSuccess);
        operations.Action(AauActionOpcode.SetNpcResponseAnswer, SetNormalResponse);
        operations.Action(AauActionOpcode.SetNpcResponsePercent, SetNormalChance);
        operations.Action(AauActionOpcode.SetNpcStrongResponseSuccess, SetStrongResponseSuccess);
        operations.Action(AauActionOpcode.SetNpcResponseStrongPercent, SetStrongChance);
        operations.Action(AauActionOpcode.SetNpcAbsoluteResponseSuccess, SetAbsoluteResponseSuccess);
        operations.Action(AauActionOpcode.SetNpcResponseAbsolutePercent, SetAbsoluteChance);
    }

    private static void AddNpcReplyExpressions(Operations operations)
    {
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

    private static AauValue ReadOriginalNpcAnswer(Invocation invocation, AauValue[] _) =>
        // The original integer-table entry advertises Boolean while returning the raw answer inside NPC Response.
        PendingNpcReply(invocation) is { } reply ? new AauValue(reply.OriginalResponse) : new AauValue(false);
}