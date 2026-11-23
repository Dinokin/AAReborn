using AAReborn.Gameplay.Actions;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Modules.Compatibility.AA2U;

internal enum AauPlayerChoice
{
    Unspecified = -1,
    Yes = 0,
    No = 1,
    Pardon = 2
}

internal sealed class AauPlayerReply
{
    private const int ResponseDisplayLimit = 10;

    internal AauPlayerReply(CampusResponse response)
    {
        Original = Encode(response);
        Normal = Original;
    }

    internal AauPlayerChoice Original
    {
        get;
    }
    internal AauPlayerChoice Normal
    {
        get; set;
    }
    internal AauPlayerChoice Strong { get; set; } = AauPlayerChoice.Unspecified;
    internal AauPlayerChoice Absolute { get; set; } = AauPlayerChoice.Unspecified;
    internal AauPlayerChoice Effective { get; private set; } = AauPlayerChoice.Unspecified;

    internal CampusResponse Commit(CampusResponse response, bool allowNormal)
    {
        Effective = allowNormal ? Normal : Encode(response);
        if (Strong != AauPlayerChoice.Unspecified)
            Effective = Strong;
        if (Absolute != AauPlayerChoice.Unspecified)
            Effective = Absolute;

        return Decode(Effective);
    }

    internal static CampusResponse Decode(AauPlayerChoice choice)
    {
        return choice switch
        {
            AauPlayerChoice.Yes => CampusResponse.Accepted,
            AauPlayerChoice.No => CampusResponse.Refused,
            AauPlayerChoice.Pardon => CampusResponse.Pardon,
            // DEVIATION: original selects its default reply row on unrecognized codes; now uses Pardon for both the reply and its effects. Reason: keep the reply and recorded outcome consistent.
            _ => CampusResponse.Pardon
        };
    }

    internal static int ReportedChoice(AauPlayerChoice choice)
    {
        return (uint)choice < ResponseDisplayLimit ? (int)choice : (int)AauPlayerChoice.Unspecified;
    }

    internal static AauPlayerChoice Encode(CampusResponse response)
    {
        return response switch
        {
            CampusResponse.Accepted => AauPlayerChoice.Yes,
            CampusResponse.Refused => AauPlayerChoice.No,
            CampusResponse.Pardon => AauPlayerChoice.Pardon,
            _ => throw new ArgumentOutOfRangeException(nameof(response))
        };
    }
}

internal enum AauPlayerConversationPhase
{
    Ended = -1,
    Opening = 0,
    Choice = 1,
    IncomingReply = 2,
    PlayerProposal = 2,
    FightResult = 2,
    NpcReply = 3
}

internal sealed record AauPlayerConversation(int Action, int Actor, int? Subject)
{
    internal AauPlayerConversationPhase Phase
    {
        get; init;
    }
    internal int Line
    {
        get; init;
    }
    internal AauPlayerChoice PlayerChoice { get; init; } = AauPlayerChoice.Unspecified;
    internal int? OtherActor
    {
        get; init;
    }
    internal int NpcResponse
    {
        get; init;
    }
}

internal readonly record struct AauPlayerAnswer(CampusResponse Response, AauPlayerChoice NativeChoice);

internal enum AauDialogueResponseKind
{
    Ordinary,
    PublicReaction,
    IncomingReply,
    FightResult
}

internal readonly record struct AauPlayerDialogueFrame(AauPlayerConversationPhase Phase, int Line, int? OtherActor, bool ChoosingAction)
{
    internal AauDialogueResponseKind ResponseKind { get; init; }
    internal int FightResponse { get; init; }
}

internal sealed partial record AauTriggerEvent
{
    internal AauPlayerReply? PlayerReply
    {
        get; init;
    }
    internal AauPlayerConversation? PlayerConversation
    {
        get; init;
    }
}

internal sealed partial class AauModuleRuntime
{
    private AauPlayerConversationPhase _playerConversationPhase = AauPlayerConversationPhase.Ended;
    private int _playerConversationLine;
    private AauPlayerConversation? _playerConversationState;
    private Func<int>? _readPlayerTarget;
    private Action<int>? _setPlayerTarget;

    internal bool ReceivesPlayerDialogue => HasSubscribers(AauEventId.PlayerConversationState) ||
        HasSubscribers(AauEventId.PlayerConversationLine) || HasSubscribers(AauEventId.HighDetailDespawning);

    internal void PublishPlayerDialogue(int player, AauPlayerConversation conversation, AauPlayerDialogueFrame frame)
    {
        int response = frame.ResponseKind switch
        {
            AauDialogueResponseKind.Ordinary => conversation.NpcResponse,
            AauDialogueResponseKind.PublicReaction => (int)CampusResponse.Refused,
            AauDialogueResponseKind.IncomingReply => (int)AauPlayerReply.Decode(conversation.PlayerChoice),
            AauDialogueResponseKind.FightResult => frame.FightResponse,
            _ => throw new ArgumentOutOfRangeException(nameof(frame))
        };
        UpdatePlayerConversation(player, conversation with
        {
            Action = frame.ChoosingAction && frame.Phase != AauPlayerConversationPhase.PlayerProposal ? -1 : conversation.Action,
            Phase = frame.Phase,
            Line = frame.Line,
            OtherActor = frame.OtherActor,
            NpcResponse = response
        });
    }

    internal AauTriggerEvent? BeginPlayerResponse(CampusConversationRequest request, CampusResponse response)
    {
        if (!HasSubscribers(AauEventId.PlayerResponse) && !HasSubscribers(AauEventId.PlayerAfterResponse))
            return null;

        var before = new AauTriggerEvent(AauEventId.PlayerResponse, request.RecipientSeat)
        {
            PlayerReply = new(response),
            PlayerConversation = new((int)request.Action, request.InitiatorSeat, request.AboutSeat)
        };
        Dispatch(before);

        return before;
    }

    internal AauPlayerAnswer CompletePlayerResponse(AauTriggerEvent before, CampusResponse response, bool allowNormal)
    {
        var reply = before.PlayerReply!;
        var effective = reply.Commit(response, allowNormal);
        Dispatch(before with
        {
            Id = AauEventId.PlayerAfterResponse
        });

        return new(effective, reply.Effective);
    }

    internal void UpdatePlayerConversation(int player, AauPlayerConversation conversation)
    {
        bool phaseChanged = _playerConversationPhase != conversation.Phase;
        if (phaseChanged)
        {
            _playerConversationPhase = conversation.Phase;
            _playerConversationState = conversation;
            Dispatch(new(AauEventId.PlayerConversationState, player)
            {
                PlayerConversation = conversation
            });
        }
        if (phaseChanged || _playerConversationLine != conversation.Line)
        {
            _playerConversationLine = conversation.Line;
            Dispatch(new(AauEventId.PlayerConversationLine, player)
            {
                PlayerConversation = conversation
            });
        }
    }

    internal void EndPlayerConversation(int player, int line)
    {
        if (_playerConversationState is not { } conversation)
            return;

        _playerConversationState = null;
        _playerConversationPhase = AauPlayerConversationPhase.Ended;
        Dispatch(new(AauEventId.PlayerConversationState, player)
        {
            PlayerConversation = conversation with
            {
                Phase = AauPlayerConversationPhase.Ended,
                Line = line
            }
        });
    }

    internal void ConnectPlayerTarget(Func<int> read, Action<int> set)
    {
        _readPlayerTarget = read;
        _setPlayerTarget = set;
    }

    internal void DisconnectPlayerTarget(Action<int> set)
    {
        if (_setPlayerTarget != set)
            return;

        _readPlayerTarget = null;
        _setPlayerTarget = null;
    }

    private int PlayerTarget(int fallback)
    {
        int seat = _readPlayerTarget?.Invoke() ?? fallback;

        return _cards.ContainsKey(seat) ? seat : -1;
    }

    private void SetPlayerTarget(int seat)
    {
        if (_cards.ContainsKey(seat))
            _setPlayerTarget?.Invoke(seat);
    }
}
