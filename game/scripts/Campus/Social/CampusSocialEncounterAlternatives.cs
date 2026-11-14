internal sealed partial class CampusSocialState
{
    internal IReadOnlyList<int> EncounterAlternativePartners(int observer, IReadOnlyList<int> candidates)
    {
        const int agreementHistoryType = 65;
        const int maximumHistoryClassExclusive = 3;
        var actor = _actors[observer];
        var eligible = new List<int>();
        foreach (int seat in candidates)
        {
            var activity = AiActivity(seat);
            if (!CanSelectEncounterAlternative(activity))
            {
                continue;
            }

            if (actor.HasLover(seat) && RelationshipLevel(observer, seat, 0) == 0 &&
                actor.Status.PairEncounterCount(seat) != 0 &&
                actor.Status.EncounterAgreement(1, seat) is not 0 &&
                actor.Status.EncounterAgreement(0, seat) is null && !actor.Events(agreementHistoryType).Any(
                    entry => entry.Class < maximumHistoryClassExclusive && entry.Value == 1 && entry.Matches(-1, observer, seat)))
            {
                eligible.Add(seat);
            }
        }

        return eligible;
    }

    private static bool CanSelectEncounterAlternative(CampusAiActivity activity)
    {
        const int firstInterruptionAction = 63;
        const int lastEncounterInterruptionAction = 67;
        const int firstSpecialIntentAction = 102;
        const int lastSpecialIntentAction = 103;
        if (activity.CanBeContacted == false || activity.F79 || activity.Flag14 || activity.Flag16 || activity.Flag32 ||
            activity.State is (int)CampusAiState.ContactRecipient or (int)CampusAiState.ContactInitiator ||
            activity.State == (int)CampusAiState.Executing && activity.PartnerSeat.HasValue)
        {
            return false;
        }

        return activity.Action != (int)CampusAction.Fight &&
            activity.Action is not (>= firstInterruptionAction and <= lastEncounterInterruptionAction) and
                not (>= firstSpecialIntentAction and <= lastSpecialIntentAction);
    }
}
