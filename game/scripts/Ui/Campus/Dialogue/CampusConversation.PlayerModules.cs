using AAReborn.Gameplay.Class.Social;
using AAReborn.Modules.Compatibility.AA2U;

namespace AAReborn.Ui.Campus.Dialogue;

internal sealed partial class CampusConversation
{
    internal int PlayerTargetSeat => _session.PlayerTarget;

    internal void SetPlayerTarget(int seat)
    {
        _session.SetPlayerTarget(seat);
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
        int? otherActor = _phase is Phase.InterruptionChoice or Phase.InterruptionReply ? _session.InterruptedPartner : null;
        var responseKind = _phase switch
        {
            Phase.PublicReactionReply => AauDialogueResponseKind.PublicReaction,
            Phase.IncomingReply => AauDialogueResponseKind.IncomingReply,
            Phase.Reply when FightResult is not null => AauDialogueResponseKind.FightResult,
            _ => AauDialogueResponseKind.Ordinary
        };
        _session.PublishDialogue(new(phase, line, otherActor, _phase is Phase.Greeting or Phase.Choices)
        {
            ResponseKind = responseKind,
            FightResponse = FightResult?.Outcome.Response ?? (int)CampusResponse.Refused
        });
    }

    private void EndAauPlayerDialogue()
    {
        _session.EndDialogue(_lineIndex);
    }
}
