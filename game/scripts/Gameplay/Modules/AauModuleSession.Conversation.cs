using AAReborn.Formats.AA2U;
using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Actions.Conversations;
using AAReborn.Gameplay.Class.Social;
using AAReborn.Gameplay.Encounters;
using AAReborn.Gameplay.Modules.Triggers;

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

internal sealed record AauConversationActors(AauModuleSession.ModuleActorIdentity? First = null, AauModuleSession.ModuleActorIdentity? Second = null) : AauEventContext;

internal sealed record AauPlayerTalkContext(AauPlayerTalkState State, int Line, int Action) : AauEventContext
{
    internal CampusConversationSession? Conversation { get; init; }
    internal AauConversationActors? Actors { get; init; }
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

internal sealed record AauConversationEndContext(int Target, int Action, CampusConversationSession? Conversation = null) : AauEventContext
{
    internal CampusSocialOutcome? Outcome { get; init; }
}

internal sealed partial class AauModuleSession
{
    private int _lastTalkLine;
    private AauPlayerTalkContext? _lastTalkState;
    private ModuleActorIdentity? _playerEncounterTarget;
    private CampusConversationSession? _playerTalk;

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
        operations.Expression(AauIntegerOpcode.GetConversationAction, static (invocation, _) => new AauValue(TalkContext(invocation)?.Action ?? 0));
        operations.Expression(AauIntegerOpcode.GetConversationAnswerId, static (invocation, _) => new AauValue(TalkContext(invocation)?.AnswerAction ?? 0));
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
            Dispatch(new AauTriggerEvent(AauEventId.PlayerConversationLine, player, frame));
        }
    }

    internal void EndPlayerTalk(CampusConversationSession conversation, int player)
    {
        if (!ReferenceEquals(_playerTalk, conversation))
            return;

        AauPlayerTalkContext? closingFrame = _lastTalkState is { } snapshot
            ? snapshot with
            {
                State = AauPlayerTalkState.Closed,
                Line = _lastTalkLine
            }
            : null;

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
        Dispatch(new AauTriggerEvent(AauEventId.PlayerConversationState, player, frame));
    }

    internal void EndConversationPair(int initiator, int recipient, int action, CampusConversationSession? conversation = null)
    {
        if (!HasListeners(AauEventId.ConversationEnded))
            return;

        EndConversation(initiator, recipient, action, conversation);
        EndConversation(recipient, initiator, action, conversation);
    }

    internal void EndConversationPair(int initiator, int recipient, int action, CampusSocialOutcome outcome)
    {
        if (!HasListeners(AauEventId.ConversationEnded))
            return;

        EndConversation(initiator, new AauConversationEndContext(recipient, action)
        {
            Outcome = outcome
        });

        EndConversation(recipient, new AauConversationEndContext(initiator, action)
        {
            Outcome = outcome
        });
    }

    internal void EndConversation(int seat, int target, int action, CampusConversationSession? conversation = null)
    {
        if (!HasListeners(AauEventId.ConversationEnded))
            return;

        EndConversation(seat, new AauConversationEndContext(target, action, conversation));
    }

    private void EndConversation(int seat, AauConversationEndContext context)
    {
        if (context.Action == (int)CampusAction.None && _game.Social.AiActivity(seat).ControllerTargetSeat is { } interruptedTarget)
            context = context with
            {
                Action = _game.Social.AiActivity(interruptedTarget).ActionId
            };

        Dispatch(new AauTriggerEvent(AauEventId.ConversationEnded, seat, context));
    }

    internal CampusEncounterRequest SelectPlayerEncounterTarget(CampusEncounterRequest request, int player)
    {
        // DEVIATION: the native pointer can target the player twice. Keep the original pair when a managed encounter requires two distinct actors.
        if (PlayerTargetOverride() is not { } target || target == player)
            return request;

        CampusEncounterRequest redirected = request.InitiatorSeat == player ? request with
            {
                RecipientSeat = target
            } :
            request.RecipientSeat == player ? request with
            {
                InitiatorSeat = target
            } : request;

        if (ReferenceEquals(redirected, request) || request.ModuleRoute is not { } route)
            return redirected;

        bool sameOwners = CurrentActor(request.InitiatorSeat)?.CharacterId == route.InitiatorId && CurrentActor(request.RecipientSeat)?.CharacterId == route.RecipientId;

        return redirected with
        {
            ModuleRoute = sameOwners ? _game.Social.BindModuleEncounterRoute(redirected.InitiatorSeat, redirected.RecipientSeat, route.Flags) : null
        };
    }

    private static void SetPlayerEncounterTarget(Invocation invocation, AauValue[] operands)
    {
        AauModuleSession session = invocation.Session;

        if (session.CurrentActor(operands[0].Integer) is not { } actor)
            return;

        if (session.EncounterPerspective is { } view)
            view.Target = actor;
        else
            session._playerEncounterTarget = actor;
    }

    private int? PlayerTargetOverride() => _playerEncounterTarget is { } actor && IsCurrentActor(actor) ? actor.Seat : null;

    private static AauValue ReadPlayerTalkAbout(Invocation invocation, AauValue[] _)
    {
        AauModuleSession session = invocation.Session;
        int? subject = session.EncounterPerspective is null ? session._playerTalk?.Subject : null;

        return new AauValue(subject ?? session._game.Social.ActiveAutonomy?.ModuleTalkAbout(session.ScriptPlayerSeat) ?? NoSeat);
    }

    private static AauValue ReadPlayerTarget(Invocation invocation, AauValue[] _)
    {
        AauModuleSession session = invocation.Session;

        if (session.EncounterPerspective is { } view)
            return new AauValue(view.Target is { } target && session.IsCurrentActor(target) ? target.Seat : NoSeat);

        int seat = session._game.ModulePlayerSeat;

        return new AauValue(session.PlayerTargetOverride() ?? session._playerTalk?.Partner ?? (invocation.Signal.Context as KeyContext)?.RoomTarget ?? session._game.Social.ActiveAutonomy?.ModulePursuitTarget ?? session._game.Social.AiActivity(seat).ControllerTargetSeat ?? NoSeat);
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
        int slot = operands[0].Integer;
        AauModuleSession session = invocation.Session;

        return invocation.Signal.Id switch
        {
            AauEventId.PlayerConversationState or AauEventId.PlayerConversationLine or AauEventId.PlayerResponse or AauEventId.PlayerAfterResponse => new AauValue(CurrentSeat(TalkContext(invocation)?.Actors)),
            AauEventId.HighDetailLoaded when invocation.Signal.Context is AauConversationActors actors => new AauValue(CurrentSeat(actors)),
            AauEventId.EncounterPositionChanged or AauEventId.HighDetailLoaded => new AauValue(session.HighDetailConversationSeat(slot)),
            _ => new AauValue(NoSeat)
        };

        int CurrentSeat(AauConversationActors? actors)
        {
            ModuleActorIdentity? actor = slot switch
            {
                0 => actors?.First,
                1 => actors?.Second,
                _ => null
            };

            return actor is { } current && session.IsCurrentActor(current) ? current.Seat : NoSeat;
        }
    }

    private static AauValue ReadTalkState(Invocation invocation, AauValue[] _) => new(invocation.Signal.Context is AauPlayerTalkContext frame ? (int)frame.State : 0);

    private static AauValue ReadTalkAnswering(Invocation invocation, AauValue[] _)
    {
        // Events 14 and 19 read the bool byte directly. State and line events carry the int snapshot.
        return invocation.Signal.Context switch
        {
            AauPlayerResponseContext reply => new AauValue(reply.Talk.Answering),
            AauPlayerTalkContext frame => new AauValue(frame.Answering ? 1 : 0),
            _ => new AauValue(0)
        };
    }

    private static AauValue ReadTalkLine(Invocation invocation, AauValue[] _) => new((invocation.Signal.Context as AauPlayerTalkContext)?.Line ?? 0);

    private static AauValue ReadTalkNpcResponse(Invocation invocation, AauValue[] _) => new((invocation.Signal.Context as AauPlayerTalkContext)?.NpcResponse ?? 0);

    private static AauValue ReadTalkPlayerResponse(Invocation invocation, AauValue[] _)
    {
        return new AauValue(invocation.Signal.Context switch
        {
            AauPlayerTalkContext frame => frame.PlayerResponse,
            AauPlayerResponseContext reply when invocation.Signal.Id == AauEventId.PlayerResponse => reply.Original,
            _ => 0
        });
    }

    private static AauValue ReadPlayerEffective(Invocation invocation, AauValue[] _) => new(invocation.Signal is { Id: AauEventId.PlayerAfterResponse, Context: AauPlayerResponseContext reply } ? reply.Effective : 0);

    private static AauPlayerResponseContext? PendingPlayerResponse(Invocation invocation) => invocation.Signal.Id == AauEventId.PlayerResponse ? invocation.Signal.Context as AauPlayerResponseContext : null;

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