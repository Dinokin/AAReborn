using AAReborn.Characters.Rendering.LowDetail;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.Actions;

internal sealed partial class CampusAutonomy
{
    private readonly Dictionary<int, (int FirstSeat, int SecondSeat)[]> _affectionReactionViews = [];

    private void ObserveAffectionReactions(int observer, IReadOnlyCollection<int> perceived)
    {
        var actor = ReadAiActivity(observer);
        if (actor.AiState == (int)CampusAiState.Executing || actor.IsEncounterActive)
        {
            return;
        }

        var pairs = new List<(int FirstSeat, int SecondSeat)>();
        foreach (int visible in perceived)
        {
            var visibleActivity = ReadAiActivity(visible);
            if (visibleActivity.PartnerSeat is not { } partner ||
                partner == observer || partner == visible)
            {
                continue;
            }

            var partnerActivity = ReadAiActivity(partner);
            if (partnerActivity.PartnerSeat != visible || !MatchesObservedAffection(visibleActivity, partnerActivity))
            {
                continue;
            }

            //553550 records every visible orientation before553D40 pair dedup.
            _social.RecordPublicAffectionWitness(
                observer,
                partnerActivity.ActionId,
                visible,
                partner);
            if (!pairs.Any(
                pair => pair.FirstSeat == visible && pair.SecondSeat == partner || pair.FirstSeat == partner && pair.SecondSeat == visible))
            {
                var observedPair = (First: visible, Second: partner);
                pairs.Add(observedPair);
                _social.ObserveAffectionPair(observer, visible, partner);
            }
        }
        if (pairs.Count != 0)
        {
            _affectionReactionViews[observer] = pairs.ToArray();
        }
    }

    private static bool MatchesObservedAffection(CampusAiActivity visibleActivity, CampusAiActivity partnerActivity)
    {
        if (visibleActivity.AiState != (int)CampusAiState.Executing || partnerActivity.AiState != (int)CampusAiState.Executing ||
            visibleActivity.ActionId is not ((int)CampusAction.Hug or (int)CampusAction.Kiss or (int)CampusAction.Touch or (int)CampusAction.RequestHug or (int)CampusAction.RequestKiss))
        {
            return false;
        }

        return partnerActivity.ActionId switch
        {
            (int)CampusAction.Hug or (int)CampusAction.RequestHug => visibleActivity.GestureId is (int)CampusGesture.HugReceive or (int)CampusGesture.HugGive,
            (int)CampusAction.Kiss or (int)CampusAction.RequestKiss => visibleActivity.GestureId is >= (int)CampusGesture.KissReceiveEqual and <= (int)CampusGesture.KissGiveShortest,
            (int)CampusAction.Touch => visibleActivity.GestureId is (int)CampusGesture.TouchFemaleReceive or (int)CampusGesture.TouchFemaleGive or (int)CampusGesture.TouchMaleGive or (int)CampusGesture.TouchMaleReceive,
            _ => false
        };
    }

    private void ObserveMassageWitnesses(int observer, IReadOnlyCollection<int> perceived)
    {
        if (ReadAiActivity(observer) is { AiState: (int)CampusAiState.Executing } or { IsEncounterActive: true })
            return;

        // 553BD0 writes each perceived orientation of the reciprocal state-7 pair.
        foreach (int visible in perceived)
        {
            var activity = ReadAiActivity(visible);
            if (!IsExecutingMassage(activity) || activity.PartnerSeat is not { } partner || partner == observer)
                continue;

            var partnerActivity = ReadAiActivity(partner);
            if (IsExecutingMassage(partnerActivity) && partnerActivity.PartnerSeat == visible)
                _social.RecordMassageWitness(observer, visible, partner);
        }

        static bool IsExecutingMassage(CampusAiActivity activity)
        {
            return activity is { AiState: (int)CampusAiState.Executing, ActionId: (int)CampusAction.Massage or (int)CampusAction.RequestMassage };
        }
    }

    private NpcReactionChoice? PlanAffectionReaction(int observerSeat, double delta)
    {
        int category = (int)NpcReactionCategory.Affection;
        double milliseconds = delta * ReactionMillisecondsPerSecond;
        var pairs = _affectionReactionViews.GetValueOrDefault(observerSeat) ?? [];

        return _publicReactions.PlanPair(
            observerSeat,
            category,
            milliseconds,
            pairs,
            pair => _social.ConversationReactionWeights(
                category,
                observerSeat,
                pair.FirstSeat,
                pair.SecondSeat),
            (operationToken, pair) => ConversationReactionOperationEnabled(observerSeat, operationToken, pair),
            (relationshipOwnerSeat, relationshipTargetSeat) => _social.RelationshipLevel(relationshipOwnerSeat, relationshipTargetSeat, PublicReactionLoveAxis),
            _draw);
    }
}
