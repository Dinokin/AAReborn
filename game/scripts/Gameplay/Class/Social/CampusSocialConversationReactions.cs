using AAReborn.Characters.Appearance;
using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Actions;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int ObserverLovesOneRow = 64;

    internal int[] ConversationReactionWeights(
        int reactionCategory,
        int observer,
        int firstObservedSeat,
        int secondObservedSeat,
        int observerClothingState = (int)ClothingPreviewState.Dressed)
    {
        const int reactionColumns = 4;
        const int ignoreRequestHistoryType = 65;
        const int maximumHistoryClassExclusive = 3;
        if (reactionCategory is not ((int)NpcReactionCategory.Conversation or (int)NpcReactionCategory.Affection))
        {
            throw new ArgumentOutOfRangeException(nameof(reactionCategory));
        }

        if (!_intrusionReactionTables.TryGetValue(reactionCategory, out var table))
        {
            string reactionTableFileName = $"jg2_01_06_{reactionCategory:D2}.lst";
            table = ReadActivityTable(reactionTableFileName, ReactionCoefficientRows, reactionColumns);
            _intrusionReactionTables[reactionCategory] = table;
        }
        if (table is null || observer == firstObservedSeat || observer == secondObservedSeat || firstObservedSeat == secondObservedSeat ||
            !_actors.TryGetValue(observer, out var actor) || !_actors.TryGetValue(firstObservedSeat, out var firstObservedActor) ||
            !_actors.TryGetValue(secondObservedSeat, out var secondObservedActor))
        {
            return new int[reactionColumns];
        }

        var relationships = _relationships;
        var firstKey = (observer, firstObservedSeat);
        if (!relationships.TryGetValue(firstKey, out var toFirst))
        {
            return new int[reactionColumns];
        }

        relationships = _relationships;
        var secondKey = (observer, secondObservedSeat);
        if (!relationships.TryGetValue(secondKey, out var toSecond))
        {
            return new int[reactionColumns];
        }

        var rows = ObserverReactionRows(actor, (firstObservedSeat, toFirst), (secondObservedSeat, toSecond));
        rows[79] = toFirst.Levels[0] == 0 && toSecond.Levels[3] != 2 ||
            toSecond.Levels[0] == 0 && toFirst.Levels[3] != 2;
        rows[80] = toFirst.Levels[0] == 0 && toSecond.Levels[0] != 0 && RelationshipLevel(secondObservedSeat, firstObservedSeat, 0) == 0 ||
            toSecond.Levels[0] == 0 && toFirst.Levels[0] != 0 && RelationshipLevel(firstObservedSeat, secondObservedSeat, 0) == 0;
        rows[81] = toFirst.Levels[0] != 0 && toSecond.Levels[0] != 0;
        rows[103] = observerClothingState == (int)ClothingPreviewState.Underwear;
        rows[104] = observerClothingState == (int)ClothingPreviewState.Naked;
        rows[122] = _recent.Any(
            recentActionEntry => recentActionEntry.Key.Recipient == observer && recentActionEntry.Key.Action == (int)CampusAction.EncourageFriendliness && recentActionEntry.Value.Acceptances != 0);
        rows[123] = actor.HasTrait(25) && !rows[ObserverLovesOneRow];
        rows[129] = actor.HasTrait(2) && (firstObservedActor.Gender == 0 || secondObservedActor.Gender == 0);
        rows[130] = actor.HasTrait(3) && (firstObservedActor.Gender == 1 || secondObservedActor.Gender == 1);
        rows[131] = actor.Status.Events(ignoreRequestHistoryType).Any(
            ignoreRequestEvent => ignoreRequestEvent.Class < maximumHistoryClassExclusive && ignoreRequestEvent.Payload == 1 &&
            (ignoreRequestEvent.Matches(-1, observer, firstObservedSeat) || ignoreRequestEvent.Matches(-1, observer, secondObservedSeat)));
        rows[132] = firstObservedActor.HasTrait(26) || firstObservedActor.HasTrait(34) || secondObservedActor.HasTrait(26) || secondObservedActor.HasTrait(34);

        return CampusConversationReactionRules.Evaluate(reactionCategory, table, rows);
    }

    private static bool[] ObserverReactionRows(Actor actor, (int Seat, CampusSocialRelation Relation) first, (int Seat, CampusSocialRelation Relation) second)
    {
        const int traitCount = 39;
        const int femaleOnlyViolentTrait = 18;
        const int arousedMood = 6;
        const int moodCount = 9;
        const int virtueCount = 5;
        const int sociabilityCount = 5;
        const int moodFirstRow = 40;
        const int virtueFirstRow = 49;
        const int sociabilityFirstRow = 54;
        const int teacherRow = 59;
        const int lovesBothRow = 63;
        const int lovesNeitherRow = 65;

        var rows = new bool[ReactionCoefficientRows];
        for (int traitId = 0; traitId < traitCount; traitId++)
            rows[traitId + 1] = actor.HasTrait(traitId) && (traitId != femaleOnlyViolentTrait || actor.Gender == 1);

        int observerMood = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? arousedMood : actor.Mood.Mode;
        if ((uint)observerMood < moodCount)
            rows[moodFirstRow + observerMood] = true;

        if ((uint)actor.Virtue < virtueCount)
            rows[virtueFirstRow + actor.Virtue] = true;

        if ((uint)actor.Sociability < sociabilityCount)
            rows[sociabilityFirstRow + actor.Sociability] = true;

        rows[teacherRow] = actor.Seat == GameSession.TeacherSeat;
        bool lovesFirst = actor.HasLover(first.Seat);
        bool lovesSecond = actor.HasLover(second.Seat);
        rows[lovesFirst && lovesSecond ? lovesBothRow : lovesFirst || lovesSecond ? ObserverLovesOneRow : lovesNeitherRow] = true;
        int low = Math.Min(first.Relation.Levels[0], second.Relation.Levels[0]);
        int high = Math.Max(first.Relation.Levels[0], second.Relation.Levels[0]);
        int loveRow = (low, high) switch
        {
            (0, 0) => 70,
            (0, 1) => 71,
            (1, 1) => 72,
            (0, 2) => 73,
            (1, 2) => 74,
            (2, 2) => 75,
            _ => -1
        };
        if (loveRow >= 0)
            rows[loveRow] = true;

        rows[76] = first.Relation.Dominates(0) || first.Relation.Dominates(1) || second.Relation.Dominates(0) || second.Relation.Dominates(1);

        return rows;
    }

    // 553AB0 emits16 each observation while the initiating slap has selected
    // native motion44/46/48. This is witness memory, not another slap outcome.
    internal void RecordPublicSlapWitness(int observer, int initiator, int victim)
    {
        const int publicSlapWitnessEvent = 16;
        if (observer != initiator && observer != victim && _actors.TryGetValue(observer, out var actor))
        {
            actor.Status.RecordEvent(
                publicSlapWitnessEvent,
                0,
                initiator,
                victim);
        }
    }

    internal void RecordConversationContestWitness(int observer, int visible, int partner)
    {
        const int contestWitnessEvent = 13;
        if (observer != visible && observer != partner && _actors.TryGetValue(observer, out var actor))
        {
            actor.Status.RecordEvent(
                contestWitnessEvent,
                0,
                visible,
                partner);
        }
    }
}
