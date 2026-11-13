internal sealed partial class CampusSocialState
{
    internal int[] ConversationReactionWeights(
        int category,
        int observer,
        int first,
        int second,
        int observerClothingState = 1)
    {
        if (category is not (5 or 6))
        {
            throw new ArgumentOutOfRangeException(nameof(category));
        }

        if (!_intrusionReactionTables.TryGetValue(category, out var table))
        {
            table = ReadActivityTable($"jg2_01_06_{category:D2}.lst", 136, 4);
            _intrusionReactionTables[category] = table;
        }
        if (table is null || observer == first || observer == second || first == second ||
            !_actors.TryGetValue(observer, out var actor) || !_actors.TryGetValue(first, out var a) ||
            !_actors.TryGetValue(second, out var b) ||
            !_relationships.TryGetValue((observer, first), out var toFirst) ||
            !_relationships.TryGetValue((observer, second), out var toSecond))
        {
            return new int[4];
        }

        var rows = new bool[136];
        for (int trait = 0; trait < 39; trait++)
        {
            rows[trait + 1] = actor.HasTrait(trait) && (trait != 18 || actor.Gender == 1);
        }

        int mood = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? 6 : actor.Mood.Mode;
        if ((uint)mood < 9)
        {
            rows[40 + mood] = true;
        }

        if ((uint)actor.Virtue < 5)
        {
            rows[49 + actor.Virtue] = true;
        }

        if ((uint)actor.Sociability < 5)
        {
            rows[54 + actor.Sociability] = true;
        }

        rows[59] = observer == 24;
        bool lovesFirst = actor.HasLover(first), lovesSecond = actor.HasLover(second);
        rows[lovesFirst && lovesSecond ? 63 : lovesFirst || lovesSecond ? 64 : 65] = true;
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
        rows[103] = observerClothingState == 3;
        rows[104] = observerClothingState == 0;
        rows[122] = _recent.Any(
            entry => entry.Key.Recipient == observer && entry.Key.Action == 8 && entry.Value.Acceptances != 0);
        rows[123] = actor.HasTrait(25) && lovesFirst == lovesSecond;
        rows[129] = actor.HasTrait(2) && (a.Gender == 0 || b.Gender == 0);
        rows[130] = actor.HasTrait(3) && (a.Gender == 1 || b.Gender == 1);
        rows[131] = actor.Events(65).Any(
            entry => entry.Class < 3 && entry.Value == 1 &&
            (entry.Matches(-1, observer, first) || entry.Matches(-1, observer, second)));
        rows[132] = a.HasTrait(26) || a.HasTrait(34) || b.HasTrait(26) || b.HasTrait(34);

        return CampusConversationReactionRules.Evaluate(category, table, rows);
    }

    // 553AB0 emits16 each observation while the initiating slap has selected
    // native motion44/46/48. This is witness memory, not another slap outcome.
    internal void RecordPublicSlapWitness(int observer, int initiator, int victim)
    {
        if (observer != initiator && observer != victim && _actors.TryGetValue(observer, out var actor))
        {
            actor.RecordEvent(
                16,
                0,
                initiator,
                victim);
        }
    }

    internal void RecordConversationContestWitness(int observer, int visible, int partner)
    {
        if (observer != visible && observer != partner && _actors.TryGetValue(observer, out var actor))
        {
            actor.RecordEvent(
                13,
                0,
                visible,
                partner);
        }
    }
}
