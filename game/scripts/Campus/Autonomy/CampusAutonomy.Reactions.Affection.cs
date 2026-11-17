internal sealed partial class CampusAutonomy
{
    private readonly Dictionary<int, (int First, int Second)[]> _affectionReactionViews = [];

    private void ObserveAffectionReactions(int observer, IReadOnlyCollection<int> perceived)
    {
        var actor = ReadAiActivity(observer);
        if (actor.State == (int)CampusAiState.Executing || actor.F79)
        {
            return;
        }

        var pairs = new List<(int First, int Second)>();
        foreach (int visible in perceived)
        {
            var first = ReadAiActivity(visible);
            if (first.PartnerSeat is not { } partner ||
                partner == observer || partner == visible)
            {
                continue;
            }

            var second = ReadAiActivity(partner);
            if (second.PartnerSeat != visible || !MatchesObservedAffection(first, second))
            {
                continue;
            }

            //553550 records every visible orientation before553D40 pair dedup.
            _social.RecordPublicAffectionWitness(
                observer,
                second.Action,
                visible,
                partner);
            if (!pairs.Any(
                pair => pair.First == visible && pair.Second == partner || pair.First == partner && pair.Second == visible))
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

    private static bool MatchesObservedAffection(CampusAiActivity first, CampusAiActivity second)
    {
        if (first.State != (int)CampusAiState.Executing || second.State != (int)CampusAiState.Executing ||
            first.Action is not ((int)CampusAction.Hug or (int)CampusAction.Kiss or (int)CampusAction.Touch or (int)CampusAction.RequestHug or (int)CampusAction.RequestKiss))
        {
            return false;
        }

        return second.Action switch
        {
            (int)CampusAction.Hug or (int)CampusAction.RequestHug => first.Motion is (int)CampusGesture.HugReceive or (int)CampusGesture.HugGive,
            (int)CampusAction.Kiss or (int)CampusAction.RequestKiss => first.Motion is >= (int)CampusGesture.KissReceiveEqual and <= (int)CampusGesture.KissGiveShortest,
            (int)CampusAction.Touch => first.Motion is (int)CampusGesture.TouchFemaleReceive or (int)CampusGesture.TouchFemaleGive or (int)CampusGesture.TouchMaleGive or (int)CampusGesture.TouchMaleReceive,
            _ => false
        };
    }

    private NpcReactionChoice? PlanAffectionReaction(int seat, double delta)
    {
        int category = (int)NpcReactionCategory.Affection;
        double milliseconds = delta * ReactionMillisecondsPerSecond;
        var pairs = _affectionReactionViews.GetValueOrDefault(seat) ?? [];

        return _publicReactions.PlanPair(
            seat,
            category,
            milliseconds,
            pairs,
            pair => _social.ConversationReactionWeights(
                category,
                seat,
                pair.First,
                pair.Second),
            (token, pair) => ConversationReactionOperationEnabled(seat, token, pair),
            (owner, target) => _social.RelationshipLevel(owner, target, PublicReactionLoveAxis),
            Draw);
    }
}
