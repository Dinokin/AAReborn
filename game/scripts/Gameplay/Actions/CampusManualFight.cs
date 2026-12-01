using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed class CampusManualFight(CampusSocialState social, CampusSocialOutcome outcome, int playerSeat)
{
    private readonly CampusSocialState.Actor? _initiator = social.ActorAt(outcome.InitiatorSeat);
    private readonly CampusSocialState.Actor? _recipient = social.ActorAt(outcome.RecipientSeat);
    private bool _conversationEnded;

    internal CampusSocialOutcome Outcome => outcome;
    internal int Partner => outcome.InitiatorSeat == playerSeat ? outcome.RecipientSeat : outcome.InitiatorSeat;
    internal int? Winner { get; private set; }
    internal bool InProgress { get; private set; } = true;
    internal bool? PartnerWon => Winner is { } winner ? winner == Partner : null;

    internal int? ResolveImpact()
    {
        Winner = social.CompleteFight(outcome);

        return Winner;
    }

    internal void FinishPresentation()
    {
        InProgress = false;
    }

    internal bool CanInterrupt(int selected, int other)
    {
        return InProgress && Winner is null &&
            (outcome.InitiatorSeat == selected && outcome.RecipientSeat == other || outcome.InitiatorSeat == other && outcome.RecipientSeat == selected);
    }

    internal void Cancel()
    {
        social.CancelPendingFight(outcome);
    }

    internal void EndConversation()
    {
        if (_conversationEnded)
            return;

        _conversationEnded = true;
        if (ReferenceEquals(social.ActorAt(outcome.InitiatorSeat), _initiator) && ReferenceEquals(social.ActorAt(outcome.RecipientSeat), _recipient))
            social.Modules?.EndConversationPair(outcome.InitiatorSeat, outcome.RecipientSeat, outcome.Action);
    }
}
