internal sealed partial class CampusSocialState
{
    internal bool CanResolvePublicAffection(int action, int initiator, int recipient)
    {
        return action is >= 44 and <= 46 && !CampusSocialRules.AdditionalFlag("disable_close_contact") &&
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
        if (action is 45 or 46 && observer != visible && observer != partner && _actors.TryGetValue(observer, out var actor))
        {
            actor.RecordEvent(
                action == 45 ? 10 : 9,
                0,
                visible,
                partner);
        }
    }
}
