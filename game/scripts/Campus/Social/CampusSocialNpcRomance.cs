internal sealed partial class CampusSocialState
{
    //5745E0 uses common contact eligibility for39..43.470E10 widget visibility
    //does not constrain the native NPC operation selected by PPX coefficients.
    internal bool CanResolveNpcRomance(
        int action,
        int initiator,
        int recipient,
        ClassData details,
        int room)
    {
        return action is >= (int)CampusAction.RecruitToClub and <= (int)CampusAction.BreakUp && initiator != recipient && _actors.ContainsKey(initiator) &&
        _actors.ContainsKey(recipient) && (action != (int)CampusAction.RecruitToClub || room >= 0) &&
        !HasFightIgnoreHistory(recipient, initiator) && GetRomanceRules() is not null && GetRules() is not null;
    }

    internal CampusSocialOutcome? ResolveNpcRomance(
        int action,
        int initiator,
        int recipient,
        ClassData details,
        int room,
        Func<int> draw,
        Action<CampusSocialOutcome>? beforeEffects = null)
    {
        if (!CanResolveNpcRomance(
            action,
            initiator,
            recipient,
            details,
            room))
        {
            return null;
        }

        RecordPublicPairContact(initiator, recipient);

        return ResolveRomanceCore(
            action,
            initiator,
            recipient,
            details,
            room,
            draw,
            outcome =>
            {
                beforeEffects?.Invoke(outcome);
                RecordPublicPairContact(initiator, recipient);
            },
            playerResponse: null,
            nativeNpc: true);
    }
}
