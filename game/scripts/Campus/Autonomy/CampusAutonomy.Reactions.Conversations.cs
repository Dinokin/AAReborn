internal sealed partial class CampusAutonomy
{
    private readonly Dictionary<int, (int First, int Second)[]> _conversationReactionViews = [];

    private void ObserveConversationReactions(int observer, IReadOnlyCollection<int> perceived)
    {
        var owner = ReadAiActivity(observer);
        if (owner.State == 7 || owner.F79 || _encounterParticipants.Contains(observer))
        {
            return;
        }

        var pairs = new List<(int First, int Second)>();
        foreach (int visible in perceived)
        {
            //553220/553CF0 use controller state, including the screen-owned
            //manual pair.45A6D0 explicitly leaves menu operation at−1.
            var first = ReadAiActivity(visible);
            if (first is not { State: 7, PartnerSeat: { } partner, Flag14: false, Flag16: false } ||
                partner == observer || _encounterParticipants.Contains(visible) || _encounterParticipants.Contains(partner))
            {
                continue;
            }

            var second = ReadAiActivity(partner);
            if (second.State != 7 || second.Action != first.Action || second.PartnerSeat != visible ||
                second.Flag14 || second.Flag16)
            {
                continue;
            }

            if (!pairs.Any(
                pair => pair.First == visible && pair.Second == partner ||
                pair.First == partner && pair.Second == visible))
            {
                pairs.Add((visible, partner));
            }
        }
        if (pairs.Count != 0)
        {
            _conversationReactionViews[observer] = pairs.ToArray();
        }
        // 553AB0's observer must be idle and perceive the initiating participant
        // while its motion is44/46/48; seeing the standing victim alone differs.
        foreach (var (routine, slap) in _publicSlaps)
        {
            if (slap.Phase == 1 && perceived.Contains(routine.Seat))
            {
                _social.RecordPublicSlapWitness(observer, routine.Seat, slap.Outcome.RecipientSeat);
            }
        }
        //5538E0 does not require553CF0's reciprocal-pointer check. The third
        //participant retains its old pointer to the selected original partner.
        foreach (var outcome in _publicConversationReactions.Values.Select(
            state => state.Outcome).Where(
                outcome => outcome.Action == 63))
        {
            if (observer == outcome.Observer || observer == outcome.Selected || observer == outcome.Other)
            {
                continue;
            }

            foreach (int visible in perceived)
            {
                if (visible == outcome.Observer || visible == outcome.Selected || visible == outcome.Other)
                {
                    _social.RecordConversationContestWitness(observer, visible,
                        visible == outcome.Selected ? outcome.Observer : outcome.Selected);
                }
            }
        }
    }

    private NpcReactionChoice? PlanConversationReaction(int seat, double delta)
    {
        (int First, int Second)[] pairs = _conversationReactionViews.GetValueOrDefault(seat) ?? [];
        int category = (int)NpcReactionCategory.Conversation;
        double milliseconds = delta * ReactionMillisecondsPerSecond;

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

    private bool ConversationReactionOperationEnabled(int actor, int token, (int First, int Second) pair)
    {
        bool Flag(string key)
        {
            return CampusSocialRules.AdditionalFlag(key);
        }

        if (token is 6 or 7)
        {
            // 5942C0 calls595BC0 with CL=2 (both contact and interruption). Pair membership determines
            // PC versus NPC settings even before594D20 chooses one target.
            bool playerPair = pair.First == _class.PlayerSeat || pair.Second == _class.PlayerSeat;
            if (!CampusIntrusionReactionRules.InteractionEnabled(
                2,
                playerPair,
                actor == _class.PlayerSeat && Flag("pc_auto_mode"),
                Flag))
            {
                return false;
            }
        }

        return !(token == 6 && Flag("disable_fighting_over_someone") || token == 2 && Flag("prevent_npc_escape"));
    }
}
