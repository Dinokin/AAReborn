internal sealed partial class CampusAutonomy
{
    private readonly Dictionary<int, (int First, int Second)[]> _conversationReactionViews = [];

    private void ObserveConversationReactions(int observer, IReadOnlyCollection<int> perceived)
    {
        var owner = ReadAiActivity(observer);
        if (owner.State == (int)CampusAiState.Executing || owner.F79 || _encounterParticipants.Contains(observer))
        {
            return;
        }

        var pairs = new List<(int First, int Second)>();
        foreach (int visible in perceived)
        {
            //553220/553CF0 use controller state, including the screen-owned
            //manual pair.45A6D0 explicitly leaves menu operation at−1.
            var first = ReadAiActivity(visible);
            if (first is not { State: (int)CampusAiState.Executing, PartnerSeat: { } partner, Flag14: false, Flag16: false } ||
                partner == observer || _encounterParticipants.Contains(visible) || _encounterParticipants.Contains(partner))
            {
                continue;
            }

            var second = ReadAiActivity(partner);
            if (second.State != (int)CampusAiState.Executing || second.Action != first.Action || second.PartnerSeat != visible ||
                second.Flag14 || second.Flag16)
            {
                continue;
            }

            if (!pairs.Any(
                pair => pair.First == visible && pair.Second == partner ||
                pair.First == partner && pair.Second == visible))
            {
                var observedPair = (First: visible, Second: partner);
                pairs.Add(observedPair);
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
            if (slap.GestureStarted && perceived.Contains(routine.Seat))
            {
                _social.RecordPublicSlapWitness(observer, routine.Seat, slap.Outcome.RecipientSeat);
            }
        }
        //5538E0 does not require553CF0's reciprocal-pointer check. The third
        //participant retains its old pointer to the selected original partner.
        foreach (var outcome in _publicConversationReactions.Values.Select(
            state => state.Outcome).Where(
                outcome => outcome.Action == FirstNativeInterruptionAction))
        {
            if (observer == outcome.Observer || observer == outcome.Selected || observer == outcome.Other)
            {
                continue;
            }

            foreach (int visible in perceived)
            {
                if (visible == outcome.Observer || visible == outcome.Selected || visible == outcome.Other)
                {
                    global::CampusSocialState receiverSocial = _social;
                    int computedObserver = observer;
                    int computedVisible = visible;
                    int computedPartner = visible == outcome.Selected ? outcome.Observer : outcome.Selected;
                    receiverSocial.RecordConversationContestWitness(computedObserver, computedVisible,
                        computedPartner);
                }
            }
        }
    }

    private NpcReactionChoice? PlanConversationReaction(int seat, double delta)
    {
        (int First, int Second)[] pairs = _conversationReactionViews.GetValueOrDefault(seat) ?? [];
        int category = (int)NpcReactionCategory.Conversation;
        int observerClothingState = (int)_actors.SchoolDay.ClothingState(seat);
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
                pair.Second,
                observerClothingState),
            (token, pair) => ConversationReactionOperationEnabled(seat, token, pair),
            (owner, target) => _social.RelationshipLevel(owner, target, PublicReactionLoveAxis),
            Draw);
    }

    private bool ConversationReactionOperationEnabled(int actor, int token, (int First, int Second) pair)
    {
        bool Flag(string key)
        {
            return CampusSocialRules.AdditionalFlag(key);
        }

        if (token is (int)NpcReactionToken.Action63 or (int)NpcReactionToken.Action64)
        {
            // 5942C0 calls595BC0 with CL=2 (both contact and interruption). Pair membership determines
            // PC versus NPC settings even before594D20 chooses one target.
            bool playerPair = pair.First == _class.PlayerSeat || pair.Second == _class.PlayerSeat;
            bool automaticPlayer = actor == _class.PlayerSeat && Flag("pc_auto_mode");
            if (!CampusIntrusionReactionRules.InteractionEnabled(
                NativePairInterruptionMode,
                playerPair,
                automaticPlayer,
                Flag))
            {
                return false;
            }
        }

        switch ((NpcReactionToken)token)
        {
            case NpcReactionToken.Action63:
                return !Flag("disable_fighting_over_someone");
            case NpcReactionToken.Escape:
                return !Flag("prevent_npc_escape");
            case NpcReactionToken.None:
            case NpcReactionToken.Action65:
            case NpcReactionToken.Action64:
            case NpcReactionToken.Observe:
            case NpcReactionToken.ObserveAlternate:
            case NpcReactionToken.Gather:
            case NpcReactionToken.OutgoingSummons:
            case NpcReactionToken.IncomingSummons:
            case NpcReactionToken.SummonTeacher:
            case NpcReactionToken.GoAway:
            case NpcReactionToken.Insult:
            case NpcReactionToken.Fight:
            case NpcReactionToken.PublicSlap:
            case NpcReactionToken.Remember:
            case NpcReactionToken.NoneAlternate:
            case NpcReactionToken.Action66:
            case NpcReactionToken.Action67:
            case NpcReactionToken.JoinThreeCharacter:
            case NpcReactionToken.AlternatePartner:
            case NpcReactionToken.EncounterGroup:
            default:

                return true;
        }
    }
}
