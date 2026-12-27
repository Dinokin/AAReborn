using AAReborn.Characters.Appearance;
using AAReborn.Gameplay.AI;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    internal int[] ConversationReactionWeights(int reactionCategory, int observer, int firstObservedSeat, int secondObservedSeat, int observerClothingState = (int)ClothingPreviewState.Dressed)
    {
        const int reactionColumns = 4;

        if (reactionCategory is not ((int)NpcReactionCategory.Conversation or (int)NpcReactionCategory.Affection))
            throw new ArgumentOutOfRangeException(nameof(reactionCategory));

        if (!_reactionTables.TryGetValue(reactionCategory, out float[][]? table))
        {
            var reactionTableFileName = $"jg2_01_06_{reactionCategory:D2}.lst";
            table = ReadActivityTable(reactionTableFileName, ReactionCoefficientRows, reactionColumns);
            _reactionTables[reactionCategory] = table;
        }

        if (table is null || observer == firstObservedSeat || observer == secondObservedSeat || firstObservedSeat == secondObservedSeat || !_actors.TryGetValue(observer, out Actor? actor) || !_actors.TryGetValue(firstObservedSeat, out Actor? firstObservedActor) || !_actors.TryGetValue(secondObservedSeat, out Actor? secondObservedActor))
            return new int[reactionColumns];

        Dictionary<(int OwnerSeat, int OtherSeat), CampusSocialRelation> relationships = _relationships;
        (int observer, int firstObservedSeat) firstKey = (observer, firstObservedSeat);

        if (!relationships.TryGetValue(firstKey, out CampusSocialRelation? toFirst))
            return new int[reactionColumns];

        relationships = _relationships;
        (int observer, int secondObservedSeat) secondKey = (observer, secondObservedSeat);

        if (!relationships.TryGetValue(secondKey, out CampusSocialRelation? toSecond))
            return new int[reactionColumns];

        Span<bool> rows = stackalloc bool[ReactionCoefficientRows];
        ObserverReactionRows(actor, (firstObservedSeat, toFirst), (secondObservedSeat, toSecond), rows);
        rows[79] = (toFirst.Levels[0] == 0 && toSecond.Levels[3] != 2) || (toSecond.Levels[0] == 0 && toFirst.Levels[3] != 2);
        rows[80] = (toFirst.Levels[0] == 0 && toSecond.Levels[0] != 0 && RelationshipLevel(secondObservedSeat, firstObservedSeat, 0) == 0) || (toSecond.Levels[0] == 0 && toFirst.Levels[0] != 0 && RelationshipLevel(firstObservedSeat, secondObservedSeat, 0) == 0);
        rows[81] = toFirst.Levels[0] != 0 && toSecond.Levels[0] != 0;
        rows[103] = observerClothingState == (int)ClothingPreviewState.Underwear;
        rows[104] = observerClothingState == (int)ClothingPreviewState.Naked;
        rows[122] = AcceptedFriendlinessAdviceThisPeriod(observer);
        rows[123] = actor.HasTrait(25) && !rows[ObserverLovesOneRow];
        rows[129] = actor.HasTrait(2) && (firstObservedActor.Gender == 0 || secondObservedActor.Gender == 0);
        rows[130] = actor.HasTrait(3) && (firstObservedActor.Gender == 1 || secondObservedActor.Gender == 1);
        rows[131] = actor.HasAcceptedIgnoreRequest(firstObservedSeat, secondObservedSeat);
        rows[132] = firstObservedActor.HasTrait(26) || firstObservedActor.HasTrait(34) || secondObservedActor.HasTrait(26) || secondObservedActor.HasTrait(34);

        return CampusConversationReactionRules.Evaluate(reactionCategory, table, rows);
    }

    // 553AB0 emits16 each observation while the initiating slap has selected
    // native motion44/46/48. This is witness memory, not another slap outcome.
    internal void RecordPublicSlapWitness(int observer, int initiator, int victim)
    {
        const int publicSlapWitnessEvent = 16;

        if (observer != initiator && observer != victim && _actors.TryGetValue(observer, out Actor? actor))
            actor.Status.RecordEvent(publicSlapWitnessEvent, 0, initiator, victim);
    }

    internal void RecordConversationContestWitness(int observer, int visible, int partner)
    {
        const int contestWitnessEvent = 13;

        if (observer != visible && observer != partner && _actors.TryGetValue(observer, out Actor? actor))
            actor.Status.RecordEvent(contestWitnessEvent, 0, visible, partner);
    }
}