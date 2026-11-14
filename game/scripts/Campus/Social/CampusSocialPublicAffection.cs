internal sealed partial class CampusSocialState
{
    private const int PublicHugWitnessHistory = 10;
    private const int PublicKissWitnessHistory = 9;

    internal bool CanResolvePublicAffection(int action, int initiator, int recipient)
    {
        return action is >= (int)CampusAction.Caress and <= (int)CampusAction.Kiss && !CampusSocialRules.AdditionalFlag("disable_close_contact") &&
        CanResolveConflict(action, initiator, recipient) && !HasFightIgnoreHistory(recipient, initiator);
    }

    internal CampusSocialOutcome? ResolvePublicAffection(
        int action,
        int initiator,
        int recipient,
        Func<int> draw,
        int room,
        int cycleDay,
        int roomOccupants,
        Action<CampusSocialOutcome> beforeOutcomeHistory)
    {
        if (!CanResolvePublicAffection(action, initiator, recipient))
        {
            return null;
        }

        RecordPublicPairContact(initiator, recipient);

        return ResolveConflict(
            action,
            initiator,
            recipient,
            draw: draw,
            beforeOutcomeHistory: outcome =>
            {
                beforeOutcomeHistory(outcome);
                RecordPublicPairContact(initiator, recipient); //43DC30 before455760 histories.
            },
            conversationRoom: room,
            cycleDay: cycleDay,
            roomOccupants: roomOccupants);
    }

    internal void RecordPublicAffectionWitness(
        int observer,
        int action,
        int visible,
        int partner)
    {
        if (action is (int)CampusAction.Hug or (int)CampusAction.Kiss && observer != visible && observer != partner && _actors.TryGetValue(observer, out var actor))
        {
            int history = action == (int)CampusAction.Hug ? PublicHugWitnessHistory : PublicKissWitnessHistory;
            actor.RecordEvent(
                history,
                0,
                visible,
                partner);
        }
    }
}
