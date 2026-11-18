internal sealed partial class CampusSocialState
{
    internal IReadOnlyList<int> EncounterAlternativePartners(int observer, IReadOnlyList<int> candidates)
    {
        const int ignoreRequestHistoryType = 65;
        const int maximumHistoryClassExclusive = 3;
        var actor = _actors[observer];
        var eligible = new List<int>();
        foreach (int candidateSeat in candidates)
        {
            var activity = AiActivity(candidateSeat);
            if (!CanSelectEncounterAlternative(activity))
            {
                continue;
            }

            if (actor.HasLover(candidateSeat) && RelationshipLevel(observer, candidateSeat, 0) == 0 &&
                actor.Status.PairEncounterCount(candidateSeat) != 0 &&
                actor.Status.EncounterAgreement(1, candidateSeat) is not 0 &&
                actor.Status.EncounterAgreement(0, candidateSeat) is null && !actor.Events(ignoreRequestHistoryType).Any(
                    ignoreRequestEvent => ignoreRequestEvent.Class < maximumHistoryClassExclusive && ignoreRequestEvent.Payload == 1 && ignoreRequestEvent.Matches(-1, observer, candidateSeat)))
            {
                eligible.Add(candidateSeat);
            }
        }

        return eligible;
    }

    private static bool CanSelectEncounterAlternative(CampusAiActivity activity)
    {
        const int firstInterruptionActionId = 63;
        const int lastEncounterInterruptionActionId = 67;
        const int firstSpecialIntentActionId = 102;
        const int lastSpecialIntentActionId = 103;
        if (activity.CanBeContacted == false || activity.IsEncounterActive || activity.PreserveActivity || activity.InteractionLocked || activity.HasGroupEncounterPairContext ||
            activity.AiState is (int)CampusAiState.ContactRecipient or (int)CampusAiState.ContactInitiator ||
            activity.AiState == (int)CampusAiState.Executing && activity.PartnerSeat.HasValue)
        {
            return false;
        }

        return activity.ActionId != (int)CampusAction.Fight &&
            activity.ActionId is not (>= firstInterruptionActionId and <= lastEncounterInterruptionActionId) and
                not (>= firstSpecialIntentActionId and <= lastSpecialIntentActionId);
    }
}
