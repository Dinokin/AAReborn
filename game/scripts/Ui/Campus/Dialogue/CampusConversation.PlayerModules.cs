using AAReborn.Gameplay.Class.Social;
using AAReborn.Modules.Compatibility.AA2U;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    private AauPlayerChoice _aauPlayerChoice = AauPlayerChoice.Unspecified;
    private bool _aauPlayerDialoguePublished;
    private int? _aauPlayerTarget;

    internal int PlayerTargetSeat => _aauPlayerTarget ?? _partner;

    internal void SetPlayerTarget(int seat)
    {
        _aauPlayerTarget = seat;
    }

    private void PublishAauPlayerLine(int line)
    {
        switch (_phase)
        {
            case Phase.Greeting:
            case Phase.IncomingQuestion:
            case Phase.PublicReactionReply:
                PublishAauPlayerDialogue(AauPlayerConversationPhase.Opening, line);
                break;
            case Phase.InterruptionReply:
                PublishAauPlayerDialogue(_interruptionDialoguePhase, line);
                break;
            case Phase.IncomingReply:
                PublishAauPlayerDialogue(AauPlayerConversationPhase.IncomingReply, line);
                break;
            case Phase.Reply when FightResult is not null:
                PublishAauPlayerDialogue(AauPlayerConversationPhase.FightResult, line);
                break;
            case Phase.Reply when _greetingFinished:
                PublishAauPlayerDialogue(AauPlayerConversationPhase.NpcReply, line);
                break;
        }
    }

    private void PublishAauPlayerDialogue(AauPlayerConversationPhase phase, int line)
    {
        if (_social.Modules is not { } modules || !modules.HasSubscribers(AauEventId.PlayerConversationState)
            && !modules.HasSubscribers(AauEventId.PlayerConversationLine) && !modules.HasSubscribers(AauEventId.HighDetailDespawning))
            return;

        int action = _phase is Phase.Greeting or Phase.Choices && phase != AauPlayerConversationPhase.PlayerProposal ? -1 : _actionId;
        int npcResponse = _phase switch
        {
            Phase.PublicReactionReply => 0,
            Phase.IncomingReply => (int)AauPlayerReply.Decode(_aauPlayerChoice),
            Phase.Reply when FightResult is { } fight => fight.Outcome.Response,
            _ => _outcome?.Response ?? (int)CampusResponse.Refused
        };
        _aauPlayerDialoguePublished = true;
        modules.UpdatePlayerConversation(_details.PlayerSeat, new(action, _partner, _subject)
        {
            Phase = phase,
            Line = line,
            OtherActor = _phase is Phase.InterruptionChoice or Phase.InterruptionReply ? _interruptedPartner : null,
            PlayerChoice = _aauPlayerChoice,
            NpcResponse = npcResponse
        });
    }

    private void EndAauPlayerDialogue()
    {
        if (!_aauPlayerDialoguePublished)
            return;

        _aauPlayerDialoguePublished = false;
        _social.Modules?.EndPlayerConversation(_details.PlayerSeat, _lineIndex);
    }
}
