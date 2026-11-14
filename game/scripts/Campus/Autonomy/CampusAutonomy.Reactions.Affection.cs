internal sealed partial class CampusAutonomy
{
    private readonly Dictionary<int, (int First, int Second)[]> _affectionReactionViews = [];

    private void ObserveAffectionReactions(int observer, IReadOnlyCollection<int> perceived)
    {
        var actor = ReadAiActivity(observer);
        if (actor.State == 7 || actor.F79)
        {
            return;
        }

        var pairs = new List<(int First, int Second)>();
        foreach (int visible in perceived)
        {
            var first = ReadAiActivity(visible);
            if (first.State != 7 || first.Action is not (45 or 46) || first.PartnerSeat is not { } partner ||
                partner == observer || partner == visible)
            {
                continue;
            }

            var second = ReadAiActivity(partner);
            if (second.State != 7 || second.Action is not (45 or 46) || second.PartnerSeat != visible)
            {
                continue;
            }

            bool motionMatches = second.Action == 45 ? first.Motion is 21 or 22 : first.Motion is >= 11 and <= 20;
            if (!motionMatches)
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
                pairs.Add((visible, partner));
            }
        }
        if (pairs.Count != 0)
        {
            _affectionReactionViews[observer] = pairs.ToArray();
        }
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
            (owner, target) => _social.RelationshipLevel(owner, target, 0),
            Draw);
    }
}
