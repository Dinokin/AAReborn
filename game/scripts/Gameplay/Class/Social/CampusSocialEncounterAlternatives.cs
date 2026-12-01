using AAReborn.Characters.Appearance;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private float[][]? _idleObservationFactors;
    private bool _loadedIdleObservationFactors;

    internal int[] IdleObservationWeights(int observer, int perceived, IReadOnlyList<int> roomSeats, ClothingPreviewState clothing)
    {
        const int choiceCount = 4;
        if (!_loadedIdleObservationFactors)
        {
            _loadedIdleObservationFactors = true;
            _idleObservationFactors = ReadActivityTable("jg2_01_06_08.lst", ReactionCoefficientRows, choiceCount);
        }

        var weights = new int[choiceCount];
        if (_idleObservationFactors is not { } factors)
            return weights;

        var actor = _actors[observer];
        var rows = new List<int> { 0 };
        for (int trait = 0; trait < 39; trait++)
        {
            if (actor.HasTrait(trait) && (trait != 18 || actor.Gender == 1))
                rows.Add(trait + 1);
        }
        const int arousedMood = 6;
        rows.Add(40 + (CampusSocialRules.AdditionalFlag("everyone_in_mood") ? arousedMood : actor.Mood.Mode));
        rows.Add(49 + actor.Virtue);
        rows.Add(54 + actor.Sociability);
        if (observer == GameSession.TeacherSeat)
            rows.Add(59);
        if (actor.HasLover(perceived))
            rows.Add(67);
        rows.Add(RelationshipLevel(observer, perceived, 0) == 0 ? 77 : 78);
        if (clothing == ClothingPreviewState.Underwear)
            rows.Add(103);
        if (clothing == ClothingPreviewState.Naked)
            rows.Add(104);
        rows.Add(roomSeats.Count < 2 ? 105 : 106);
        if (roomSeats.Count >= 3)
            rows.Add(107);

        if (_recent.Any(entry => entry.Key.Recipient == observer && entry.Key.Action == (int)CampusAction.EncourageFriendliness && entry.Value.Acceptances > 0))
            rows.Add(122);
        int alternativeCount = EncounterAlternativeCount(actor, roomSeats);
        if (alternativeCount < 2)
            rows.Add(alternativeCount == 1 ? 124 : 125);
        if (RecentlyAskedToIgnore(actor, perceived))
            rows.Add(131);

        for (int choice = 0; choice < weights.Length; choice++)
        {
            float weight = 1;
            foreach (int row in rows)
                weight *= factors[row][choice];

            weights[choice] = CampusAiMath.RoundWeight(weight);
        }

        return weights;
    }

    internal IReadOnlyList<int> EncounterAlternativePartners(int observer, IReadOnlyList<int> candidates)
    {
        var actor = _actors[observer];
        var eligible = new List<int>();
        foreach (int candidateSeat in candidates)
            if (CanSelectEncounterAlternative(actor, candidateSeat))
                eligible.Add(candidateSeat);

        return eligible;
    }

    private int EncounterAlternativeCount(Actor actor, IReadOnlyList<int> candidates)
    {
        int eligible = 0;
        for (int index = 0; index < candidates.Count; index++)
            if (CanSelectEncounterAlternative(actor, candidates[index]) && ++eligible == 2)
                break;

        return eligible;
    }

    private bool CanSelectEncounterAlternative(Actor actor, int candidateSeat)
    {
        return CanSelectEncounterAlternative(AiActivity(candidateSeat)) && actor.HasLover(candidateSeat) && RelationshipLevel(actor.Seat, candidateSeat, 0) == 0 &&
            actor.Status.PairEncounterCount(candidateSeat) != 0 && actor.Status.EncounterAgreement(1, candidateSeat) is not 0 &&
            actor.Status.EncounterAgreement(0, candidateSeat) is null && !RecentlyAskedToIgnore(actor, candidateSeat);
    }

    private static bool RecentlyAskedToIgnore(Actor actor, int seat)
    {
        const int ignoreRequestHistoryType = 65;
        const int maximumHistoryClassExclusive = 3;

        return actor.Status.Events(ignoreRequestHistoryType).Any(
            entry => entry.Class < maximumHistoryClassExclusive && entry.Payload == 1 && entry.Matches(-1, actor.Seat, seat));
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
