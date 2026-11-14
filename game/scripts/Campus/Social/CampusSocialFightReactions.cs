internal sealed partial class CampusSocialState
{
    private const int FightReactionRows = 136;
    private const int FightReactionColumns = 7;
    private const int FightReactionTraits = 39;
    private const int FightReactionMoodModes = 9;
    private const int FightReactionVirtueCount = 5;

    internal int[] FightReactionWeights(
        int observer,
        int first,
        int second,
        bool eligibleRoomTarget)
    {
        var firstKey = (observer, first);
        var secondKey = (observer, second);
        if (!_intrusionReactionTables.TryGetValue((int)NpcReactionCategory.Fight, out var table))
        {
            _intrusionReactionTables[(int)NpcReactionCategory.Fight] = table = ReadActivityTable("jg2_01_06_04.lst", FightReactionRows, FightReactionColumns);
        }

        if (table is null || observer == first || observer == second || first == second ||
            !_actors.TryGetValue(observer, out var actor) || !_actors.ContainsKey(first) || !_actors.ContainsKey(second) ||
            !_relationships.TryGetValue(firstKey, out var a) ||
            !_relationships.TryGetValue(secondKey, out var b))
        {
            return new int[FightReactionColumns];
        }

        var rows = new bool[FightReactionRows];
        for (int trait = 0; trait < FightReactionTraits; trait++)
        {
            rows[1 + trait] = actor.HasTrait(trait) && (trait != 18 || actor.Gender == 1);
        }

        int mood = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? 6 : actor.Mood.Mode;
        if ((uint)mood < FightReactionMoodModes)
        {
            rows[40 + mood] = true;
        }

        if ((uint)actor.Virtue < FightReactionVirtueCount)
        {
            rows[49 + actor.Virtue] = true;
        }

        rows[59] = observer == ClassSaves.TeacherSeat;
        bool firstLover = actor.HasLover(first), secondLover = actor.HasLover(second);
        rows[firstLover && secondLover ? 63 : firstLover || secondLover ? 64 : 65] = true;
        rows[70] = a.Levels[0] == 0 && b.Levels[0] == 0;
        rows[eligibleRoomTarget ? 126 : 127] = true;
        rows[129] = actor.HasTrait(2) && (_actors[first].Gender == 0 || _actors[second].Gender == 0);
        rows[130] = actor.HasTrait(3) && (_actors[first].Gender == 1 || _actors[second].Gender == 1);
        rows[131] = HasFightIgnoreHistory(observer, first) || HasFightIgnoreHistory(observer, second);

        return CampusFightReactionRules.Evaluate(table, rows);
    }

    internal bool HasFightIgnoreHistory(int observer, int target)
    {
        return _actors.TryGetValue(observer, out var actor) && actor.Events(65).Any(
            entry =>
            entry.Class < 3 && entry.Value == 1 && entry.Matches(-1, observer, target));
    }

    internal void RecordPublicFightWitness(int observer, int visible, int partner)
    {
        if (observer != visible && observer != partner && _actors.TryGetValue(observer, out var actor))
        {
            actor.RecordEvent(
                15,
                0,
                visible,
                partner);
        }
    }

    internal void RecordFightTeacherSummons()
    {
        if (_actors.TryGetValue(ClassSaves.TeacherSeat, out var teacher))
        {
            teacher.RecordEvent(55, 0);
        }
    }

    internal bool ApplyFightReaction(
        int token,
        int observer,
        int target,
        int otherTarget,
        Func<int> draw)
    {
        if (!_actors.TryGetValue(observer, out var actor) || !_actors.ContainsKey(target) ||
            !_actors.ContainsKey(otherTarget) || GetRules() is not { } rules)
        {
            return false;
        }
        // Same common592D80 tail as intrusion reactions, with BOTH copied
        // relationship blocks and both mood-source targets populated.
        if (!_loadedReactionEffects)
        {
            _loadedReactionEffects = true;
            _reactionRelationships = ReadActivityTable("jg2_01_02_08.lst", 25, 4);
            _reactionMoods = ReadActivityTable("jg2_01_01_07.lst", 28, 9);
            _reactionMoodTraits = ReadActivityTable("jg2_00_00_04.lst", 40, 2);
        }
        if (_reactionRelationships is null || _reactionMoods is null || _reactionMoodTraits is null)
        {
            return false;
        }

        int[] points = _reactionRelationships[CampusFightReactionRules.RelationshipRow(token)]
            .Select(
                value => (int)value).ToArray();
        if (points.Sum() != 0)
        {
            foreach (int seat in new[]
            {
                target,
                otherTarget
            })
            {
                rules.ApplyRelationshipValues(
                    points,
                    actor,
                    _actors[seat],
                    _relationships[(observer, seat)],
                    draw,
                    requireTransformedSum: false);
                actor.RefreshContactHistory(seat);
                actor.RefreshGrievance(seat);
            }
        }

        float[] computedSource = _reactionMoods[CampusFightReactionRules.MoodRow(token)];
        int[] moods = CampusEncounterInterruptionEffects.MoodPoints(
            computedSource,
            _reactionMoodTraits,
            actor.HasTrait);
        if (moods.Sum() == 0)
        {
            return true;
        }

        actor.Mood.Apply(
            moods,
            draw);
        foreach (int seat in new[]
        {
            target,
            otherTarget
        })
        {
            var other = _actors[seat];
            actor.RecordMoodSources(other, moods);
        }

        return true;
    }
}
