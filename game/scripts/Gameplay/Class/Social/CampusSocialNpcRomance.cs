using AAReborn.Gameplay.Actions;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    //5745E0 uses common contact eligibility for39..43.470E10 widget visibility
    //does not constrain the native NPC operation selected by PPX coefficients.
    internal bool CanResolveNpcRomance(
        int action,
        int initiator,
        int recipient,
        ClassData details,
        int conversationRoom)
    {
        return action is >= (int)CampusAction.RecruitToClub and <= (int)CampusAction.BreakUp && initiator != recipient && _actors.ContainsKey(initiator) &&
        _actors.ContainsKey(recipient) && (action != (int)CampusAction.RecruitToClub || conversationRoom >= 0) &&
        !HasFightIgnoreHistory(recipient, initiator) && GetRomanceRules() is not null && GetRules() is not null;
    }

    internal CampusSocialOutcome? ResolveNpcRomance(
        int action,
        int initiator,
        int recipient,
        ClassData details,
        int conversationRoom,
        Func<int> draw,
        Action<CampusSocialOutcome>? beforeEffects = null)
    {
        if (!CanResolveNpcRomance(
            action,
            initiator,
            recipient,
            details,
            conversationRoom))
        {
            return null;
        }

        RecordPublicPairContact(initiator, recipient);

        return ResolveRomanceCore(
            action,
            initiator,
            recipient,
            details,
            conversationRoom,
            draw,
            outcome =>
            {
                beforeEffects?.Invoke(outcome);
                RecordPublicPairContact(initiator, recipient);
            },
            playerResponseOverride: null,
            nativeNpc: true);
    }
}
