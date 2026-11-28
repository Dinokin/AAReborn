using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Modules;

internal enum AauPlayerTalkState
{
    Closed = -1,
    Opening = 0,
    Choosing = 1,
    Reply = 2,
    Finished = 3,
    ObserverResult = 4,
    TargetResult = 5,
    DismissalOrContestEnd = 6
}

internal sealed record AauPlayerTalkContext(AauPlayerTalkState State, int Line, int Action) : AauEventContext
{
    internal int AnswerAction { get; init; } = -1;
    internal int NpcResponse { get; init; } = -1;
    internal int PlayerResponse { get; init; } = -1;
    internal bool Answering { get; init; }
}

internal sealed record AauPlayerResponseContext(AauPlayerTalkContext Talk, int Original) : AauEventContext
{
    internal int Normal { get; set; } = Original;
    internal int Strong { get; set; } = -1;
    internal int Absolute { get; set; } = -1;
    internal int Effective { get; set; } = -1;
}

internal sealed record AauConversationEndContext(int Target, int Action) : AauEventContext;

internal sealed partial class AauModuleSession
{
    private AauPlayerTalkContext? _lastTalkState;
    private int _lastTalkLine;
    private CampusConversationSession? _playerTalk;
    private ModuleActorIdentity? _playerEncounterTarget;

    static partial void AddConversationOperations(Operations operations)
    {
        operations.Action(AauActionOpcode.SetPCResponse, SetNormalPlayerResponse);
        operations.Action(AauActionOpcode.SetStrongResponse, SetStrongPlayerResponse);
        operations.Action(AauActionOpcode.SetAbsoluteResponse, SetAbsolutePlayerResponse);
        operations.Action(AauActionOpcode.SetPCTarget, SetPlayerEncounterTarget);
        operations.Expression(AauIntegerOpcode.GetConversationState, ReadTalkState);
        operations.Expression(AauIntegerOpcode.GetConversationLine, ReadTalkLine);
        operations.Expression(AauIntegerOpcode.GetConversationActor, ReadTalkActor);
        operations.Expression(AauIntegerOpcode.GetConversationNpcResponse, ReadTalkNpcResponse);
        operations.Expression(AauIntegerOpcode.GetConversationPcResponse, ReadTalkPlayerResponse);
        operations.Expression(AauIntegerOpcode.GetConversationAction, static (invocation, _) => new(TalkContext(invocation)?.Action ?? 0));
        operations.Expression(AauIntegerOpcode.GetConversationAnswerId, static (invocation, _) => new(TalkContext(invocation)?.AnswerAction ?? 0));
        operations.Expression(AauIntegerOpcode.GetConversationCurrentlyAnswering, ReadTalkAnswering);
        operations.Expression(AauIntegerOpcode.GetEffectivePcResponse, ReadPlayerEffective);
        operations.Expression(AauIntegerOpcode.PCTalkAbout, ReadPlayerTalkAbout);
        operations.Expression(AauIntegerOpcode.GetPcTarget, ReadPlayerTarget);
    }

    internal void BeginPlayerTalk(CampusConversationSession conversation)
    {
        if (ReferenceEquals(_playerTalk, conversation))
            return;

        _playerEncounterTarget = null;
        _playerTalk = conversation;
        _lastTalkState = null;
    }

    internal void ObservePlayerTalk(CampusConversationSession conversation, int player, AauPlayerTalkContext frame)
    {
        BeginPlayerTalk(conversation);
        bool stateChanged = _lastTalkState?.State != frame.State;
        _lastTalkState = frame;
        if (stateChanged)
            DispatchPlayerConversationState(player, frame);
        if (stateChanged || _lastTalkLine != frame.Line)
        {
            _lastTalkLine = frame.Line;
            Dispatch(new(AauEventId.PlayerConversationLine, player, frame));
        }
    }

    internal void EndPlayerTalk(CampusConversationSession conversation, int player)
    {
        if (!ReferenceEquals(_playerTalk, conversation))
            return;

        var closingFrame = _lastTalkState is { } snapshot ? snapshot with { State = AauPlayerTalkState.Closed, Line = _lastTalkLine } : null;
        if (_moduleEncounterView is { } view && ReferenceEquals(view.EndingTalk, conversation))
        {
            view.ClosingFrame = closingFrame;
            RequestScriptedEncounterClose(view);
        }
        else if (closingFrame is not null)
        {
            DispatchPlayerConversationState(player, closingFrame);
        }

        if (ReferenceEquals(_playerTalk, conversation))
            _playerTalk = null;
    }

    private void DispatchPlayerConversationState(int player, AauPlayerTalkContext frame)
    {
        Dispatch(new(AauEventId.PlayerConversationState, player, frame));
    }

    internal void EndConversationPair(int initiator, int recipient, int action)
    {
        if (!HasListeners(AauEventId.ConversationEnded))
            return;

        EndConversation(initiator, recipient, action);
        EndConversation(recipient, initiator, action);
    }

    internal void EndConversation(int seat, int target, int action)
    {
        if (!HasListeners(AauEventId.ConversationEnded))
            return;

        if (action == (int)CampusAction.None && _game.Social.AiActivity(seat).ControllerTargetSeat is { } interruptedTarget)
            action = _game.Social.AiActivity(interruptedTarget).ActionId;

        Dispatch(new(AauEventId.ConversationEnded, seat, new AauConversationEndContext(target, action)));
    }

    internal CampusEncounterRequest SelectPlayerEncounterTarget(CampusEncounterRequest request, int player)
    {
        // DEVIATION: the native pointer can target the player twice. Keep the original pair when a managed encounter requires two distinct actors.
        if (PlayerTargetOverride() is not { } target || target == player)
            return request;

        if (request.InitiatorSeat == player)
            return request with { RecipientSeat = target };
        if (request.RecipientSeat == player)
            return request with { InitiatorSeat = target };

        return request;
    }

    private static void SetPlayerEncounterTarget(Invocation invocation, AauValue[] operands)
    {
        var session = invocation.Session;
        if (session.CurrentActor(operands[0].Integer) is not { } actor)
            return;

        if (session.EncounterPerspective is { } view)
            view.Target = actor;
        else
            session._playerEncounterTarget = actor;
    }

    private int? PlayerTargetOverride()
    {
        return _playerEncounterTarget is { } actor && IsCurrentActor(actor) ? actor.Seat : null;
    }

    private static AauValue ReadPlayerTalkAbout(Invocation invocation, AauValue[] _)
    {
        var session = invocation.Session;
        int? subject = session.EncounterPerspective is null ? session._playerTalk?.Subject : null;
        return new(subject ?? session._game.Social.ActiveAutonomy?.ModuleTalkAbout(session.ScriptPlayerSeat) ?? NoSeat);
    }

    private static AauValue ReadPlayerTarget(Invocation invocation, AauValue[] _)
    {
        var session = invocation.Session;
        if (session.EncounterPerspective is { } view)
            return new(view.Target is { } target && session.IsCurrentActor(target) ? target.Seat : NoSeat);

        int seat = session._game.ModulePlayerSeat;
        return new(session.PlayerTargetOverride() ?? session._playerTalk?.Partner ?? (invocation.Signal.Context as KeyContext)?.RoomTarget ??
            session._game.Social.ActiveAutonomy?.ModulePursuitTarget ?? session._game.Social.AiActivity(seat).ControllerTargetSeat ?? NoSeat);
    }

    private static AauPlayerTalkContext? TalkContext(Invocation invocation)
    {
        return invocation.Signal.Context switch
        {
            AauPlayerTalkContext frame => frame,
            AauPlayerResponseContext reply => reply.Talk,
            _ => null
        };
    }

    private static AauValue ReadTalkActor(Invocation invocation, AauValue[] operands)
    {
        return invocation.Signal.Id switch
        {
            AauEventId.PlayerConversationState or AauEventId.PlayerConversationLine or AauEventId.PlayerResponse or AauEventId.PlayerAfterResponse or AauEventId.EncounterPositionChanged or AauEventId.HighDetailLoaded => new(invocation.Session.HighDetailConversationSeat(operands[0].Integer)),
            _ => new(NoSeat)
        };
    }

    private static AauValue ReadTalkState(Invocation invocation, AauValue[] _)
    {
        return new(invocation.Signal.Context is AauPlayerTalkContext frame ? (int)frame.State : 0);
    }

    private static AauValue ReadTalkAnswering(Invocation invocation, AauValue[] _)
    {
        // Events 14 and 19 read the bool byte directly. State and line events carry the int snapshot.
        return invocation.Signal.Context switch
        {
            AauPlayerResponseContext reply => new(reply.Talk.Answering),
            AauPlayerTalkContext frame => new(frame.Answering ? 1 : 0),
            _ => new(0)
        };
    }

    private static AauValue ReadTalkLine(Invocation invocation, AauValue[] _)
    {
        return new((invocation.Signal.Context as AauPlayerTalkContext)?.Line ?? 0);
    }

    private static AauValue ReadTalkNpcResponse(Invocation invocation, AauValue[] _)
    {
        return new((invocation.Signal.Context as AauPlayerTalkContext)?.NpcResponse ?? 0);
    }

    private static AauValue ReadTalkPlayerResponse(Invocation invocation, AauValue[] _)
    {
        return new(invocation.Signal.Context switch
        {
            AauPlayerTalkContext frame => frame.PlayerResponse,
            AauPlayerResponseContext reply when invocation.Signal.Id == AauEventId.PlayerResponse => reply.Original,
            _ => 0
        });
    }

    private static AauValue ReadPlayerEffective(Invocation invocation, AauValue[] _)
    {
        return new(invocation.Signal is { Id: AauEventId.PlayerAfterResponse, Context: AauPlayerResponseContext reply } ? reply.Effective : 0);
    }

    private static AauPlayerResponseContext? PendingPlayerResponse(Invocation invocation)
    {
        return invocation.Signal.Id == AauEventId.PlayerResponse ? invocation.Signal.Context as AauPlayerResponseContext : null;
    }

    private static void SetNormalPlayerResponse(Invocation invocation, AauValue[] operands)
    {
        if (PendingPlayerResponse(invocation) is { } reply)
            reply.Normal = operands[0].Integer;
    }

    private static void SetStrongPlayerResponse(Invocation invocation, AauValue[] operands)
    {
        if (PendingPlayerResponse(invocation) is { } reply)
            reply.Strong = operands[0].Integer;
    }

    private static void SetAbsolutePlayerResponse(Invocation invocation, AauValue[] operands)
    {
        if (PendingPlayerResponse(invocation) is { } reply)
            reply.Absolute = operands[0].Integer;
    }
}
