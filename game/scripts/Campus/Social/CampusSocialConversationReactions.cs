internal sealed partial class CampusSocialState
{
    internal int[] ConversationReactionWeights(
        int category,
        int observer,
        int first,
        int second,
        int observerClothingState = (int)ClothingPreviewState.Dressed)
    {
        const int reactionColumns = 4;
        const int traitCount = 39;
        const int femaleOnlyTrait = 18;
        const int everyoneMood = 6;
        const int moodCount = 9;
        const int virtueCount = 5;
        const int sociabilityCount = 5;
        const int moodFirstRow = 40;
        const int virtueFirstRow = 49;
        const int sociabilityFirstRow = 54;
        const int teacherRow = 59;
        const int lovesBothRow = 63;
        const int lovesOneRow = 64;
        const int lovesNeitherRow = 65;
        const int agreementHistoryType = 65;
        const int maximumHistoryClassExclusive = 3;
        if (category is not ((int)NpcReactionCategory.Conversation or (int)NpcReactionCategory.Affection))
        {
            throw new ArgumentOutOfRangeException(nameof(category));
        }

        if (!_intrusionReactionTables.TryGetValue(category, out var table))
        {
            string computedFile5 = $"jg2_01_06_{category:D2}.lst";
            table = ReadActivityTable(computedFile5, ReactionCoefficientRows, reactionColumns);
            _intrusionReactionTables[category] = table;
        }
        if (table is null || observer == first || observer == second || first == second ||
            !_actors.TryGetValue(observer, out var actor) || !_actors.TryGetValue(first, out var a) ||
            !_actors.TryGetValue(second, out var b))
        {
            return new int[reactionColumns];
        }

        var relationships = _relationships;
        var firstKey = (observer, first);
        if (!relationships.TryGetValue(firstKey, out var toFirst))
        {
            return new int[reactionColumns];
        }

        relationships = _relationships;
        var secondKey = (observer, second);
        if (!relationships.TryGetValue(secondKey, out var toSecond))
        {
            return new int[reactionColumns];
        }

        var rows = new bool[ReactionCoefficientRows];
        for (int trait = 0; trait < traitCount; trait++)
        {
            rows[trait + 1] = actor.HasTrait(trait) && (trait != femaleOnlyTrait || actor.Gender == 1);
        }

        int mood = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? everyoneMood : actor.Mood.Mode;
        if ((uint)mood < moodCount)
        {
            rows[moodFirstRow + mood] = true;
        }

        if ((uint)actor.Virtue < virtueCount)
        {
            rows[virtueFirstRow + actor.Virtue] = true;
        }

        if ((uint)actor.Sociability < sociabilityCount)
        {
            rows[sociabilityFirstRow + actor.Sociability] = true;
        }

        rows[teacherRow] = observer == ClassSaves.TeacherSeat;
        bool lovesFirst = actor.HasLover(first), lovesSecond = actor.HasLover(second);
        rows[lovesFirst && lovesSecond ? lovesBothRow : lovesFirst || lovesSecond ? lovesOneRow : lovesNeitherRow] = true;
        int low = Math.Min(toFirst.Levels[0], toSecond.Levels[0]);
        int high = Math.Max(toFirst.Levels[0], toSecond.Levels[0]);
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
        {
            rows[loveRow] = true;
        }

        rows[76] = toFirst.Dominates(0) || toFirst.Dominates(1) || toSecond.Dominates(0) || toSecond.Dominates(1);
        rows[79] = toFirst.Levels[0] == 0 && toSecond.Levels[3] != 2 ||
            toSecond.Levels[0] == 0 && toFirst.Levels[3] != 2;
        rows[80] = toFirst.Levels[0] == 0 && toSecond.Levels[0] != 0 && RelationshipLevel(second, first, 0) == 0 ||
            toSecond.Levels[0] == 0 && toFirst.Levels[0] != 0 && RelationshipLevel(first, second, 0) == 0;
        rows[81] = toFirst.Levels[0] != 0 && toSecond.Levels[0] != 0;
        rows[103] = observerClothingState == (int)ClothingPreviewState.Underwear;
        rows[104] = observerClothingState == (int)ClothingPreviewState.Naked;
        rows[122] = _recent.Any(
            entry => entry.Key.Recipient == observer && entry.Key.Action == (int)CampusAction.EncourageFriendliness && entry.Value.Acceptances != 0);
        rows[123] = actor.HasTrait(25) && lovesFirst == lovesSecond;
        rows[129] = actor.HasTrait(2) && (a.Gender == 0 || b.Gender == 0);
        rows[130] = actor.HasTrait(3) && (a.Gender == 1 || b.Gender == 1);
        rows[131] = actor.Events(agreementHistoryType).Any(
            entry => entry.Class < maximumHistoryClassExclusive && entry.Value == 1 &&
            (entry.Matches(-1, observer, first) || entry.Matches(-1, observer, second)));
        rows[132] = a.HasTrait(26) || a.HasTrait(34) || b.HasTrait(26) || b.HasTrait(34);

        return CampusConversationReactionRules.Evaluate(category, table, rows);
    }

    // 553AB0 emits16 each observation while the initiating slap has selected
    // native motion44/46/48. This is witness memory, not another slap outcome.
    internal void RecordPublicSlapWitness(int observer, int initiator, int victim)
    {
        const int publicSlapWitnessEvent = 16;
        if (observer != initiator && observer != victim && _actors.TryGetValue(observer, out var actor))
        {
            actor.RecordEvent(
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
            actor.RecordEvent(
                contestWitnessEvent,
                0,
                visible,
                partner);
        }
    }
}
