using AAReborn.Gameplay.AI;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int FightReactionRows = 136;
    private const int FightReactionColumns = 7;
    private const int FightReactionTraitCount = 39;
    private const int FightReactionMoodAxisCount = 9;
    private const int FightReactionVirtueCount = 5;

    internal int[] FightReactionWeights(
        int observer,
        int firstFighterSeat,
        int secondFighterSeat,
        bool eligibleRoomTarget)
    {
        var firstKey = (observer, firstFighterSeat);
        var secondKey = (observer, secondFighterSeat);
        if (!_intrusionReactionTables.TryGetValue((int)NpcReactionCategory.Fight, out var table))
        {
            _intrusionReactionTables[(int)NpcReactionCategory.Fight] = table = ReadActivityTable("jg2_01_06_04.lst", FightReactionRows, FightReactionColumns);
        }

        if (table is null || observer == firstFighterSeat || observer == secondFighterSeat || firstFighterSeat == secondFighterSeat ||
            !_actors.TryGetValue(observer, out var actor) || !_actors.ContainsKey(firstFighterSeat) || !_actors.ContainsKey(secondFighterSeat) ||
            !_relationships.TryGetValue(firstKey, out var observerTowardFirst) ||
            !_relationships.TryGetValue(secondKey, out var observerTowardSecond))
        {
            return new int[FightReactionColumns];
        }

        var rows = new bool[FightReactionRows];
        for (int traitId = 0; traitId < FightReactionTraitCount; traitId++)
        {
            rows[1 + traitId] = actor.HasTrait(traitId) && (traitId != 18 || actor.Gender == 1);
        }

        int observerMood = CampusSocialRules.AdditionalFlag("everyone_in_mood") ? 6 : actor.Mood.Mode;
        if ((uint)observerMood < FightReactionMoodAxisCount)
        {
            rows[40 + observerMood] = true;
        }

        if ((uint)actor.Virtue < FightReactionVirtueCount)
        {
            rows[49 + actor.Virtue] = true;
        }

        rows[59] = observer == GameSession.TeacherSeat;
        bool firstLover = actor.HasLover(firstFighterSeat), secondLover = actor.HasLover(secondFighterSeat);
        rows[firstLover && secondLover ? 63 : firstLover || secondLover ? 64 : 65] = true;
        rows[70] = observerTowardFirst.Levels[0] == 0 && observerTowardSecond.Levels[0] == 0;
        rows[eligibleRoomTarget ? 126 : 127] = true;
        rows[129] = actor.HasTrait(2) && (_actors[firstFighterSeat].Gender == 0 || _actors[secondFighterSeat].Gender == 0);
        rows[130] = actor.HasTrait(3) && (_actors[firstFighterSeat].Gender == 1 || _actors[secondFighterSeat].Gender == 1);
        rows[131] = HasFightIgnoreHistory(observer, firstFighterSeat) || HasFightIgnoreHistory(observer, secondFighterSeat);

        return CampusFightReactionRules.Evaluate(table, rows);
    }

    internal bool HasFightIgnoreHistory(int observer, int ignoredSubjectSeat)
    {
        return _actors.TryGetValue(observer, out var actor) && actor.Events(65).Any(
            ignoreRequestEvent =>
            ignoreRequestEvent.Class < 3 && ignoreRequestEvent.Payload == 1 && ignoreRequestEvent.Matches(-1, observer, ignoredSubjectSeat));
    }

    internal void RecordPublicFightWitness(int observer, int visible, int partner)
    {
        if (observer != visible && observer != partner && _actors.TryGetValue(observer, out var actor))
        {
            actor.Status.RecordEvent(
                15,
                0,
                visible,
                partner);
        }
    }

    internal void RecordFightTeacherSummons()
    {
        if (_actors.TryGetValue(GameSession.TeacherSeat, out var teacher))
        {
            teacher.Status.RecordEvent(55, 0);
        }
    }

    internal bool ApplyFightReaction(
        int reactionToken,
        int observer,
        int firstTargetSeat,
        int otherTarget,
        Func<int> draw)
    {
        if (!_actors.TryGetValue(observer, out var actor) || !_actors.ContainsKey(firstTargetSeat) ||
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

        int[] points = _reactionRelationships[CampusFightReactionRules.RelationshipRow(reactionToken)]
            .Select(
                relationshipPoint => (int)relationshipPoint).ToArray();
        if (points.Sum() != 0)
        {
            foreach (int relationshipTargetSeat in new[]
            {
                firstTargetSeat,
                otherTarget
            })
            {
                rules.ApplyRelationshipValues(
                    points,
                    actor,
                    _actors[relationshipTargetSeat],
                    _relationships[(observer, relationshipTargetSeat)],
                    draw,
                    requireTransformedSum: false);
                actor.RefreshContactHistory(relationshipTargetSeat);
                actor.RefreshGrievance(relationshipTargetSeat);
            }
        }

        float[] moodRowValues = _reactionMoods[CampusFightReactionRules.MoodRow(reactionToken)];
        int[] moods = CampusEncounterInterruptionEffects.MoodPoints(
            moodRowValues,
            _reactionMoodTraits,
            actor.HasTrait);
        if (moods.Sum() == 0)
        {
            return true;
        }

        actor.Mood.Apply(
            moods,
            draw);
        foreach (int moodSourceSeat in new[]
        {
            firstTargetSeat,
            otherTarget
        })
        {
            var moodSourceActor = _actors[moodSourceSeat];
            actor.RecordMoodSources(moodSourceActor, moods);
        }

        return true;
    }
}
