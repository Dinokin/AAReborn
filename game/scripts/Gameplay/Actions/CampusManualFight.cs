using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed class CampusManualFight(CampusSocialState social, CampusSocialOutcome outcome, int playerSeat)
{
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

    internal void EndWithoutReply()
    {
        social.Modules?.EndConversation(outcome.InitiatorSeat, outcome.RecipientSeat, outcome.Action, CampusSocialState.Draw);
    }

    internal bool CanInterrupt(int selected, int other)
    {
        return InProgress && Winner is null &&
            (outcome.InitiatorSeat == selected && outcome.RecipientSeat == other || outcome.InitiatorSeat == other && outcome.RecipientSeat == selected);
    }

    internal void Cancel()
    {
        social.CancelManualPendingFight(outcome);
    }
}
