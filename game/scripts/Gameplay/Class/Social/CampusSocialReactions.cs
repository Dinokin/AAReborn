namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int ObserverLovesOneRow = 64;

    private const int ReactionCoefficientRows = 136;
    private const int ReactionRelationshipRows = 25;
    private const int ReactionRelationshipColumns = 4;

    private const int ReactionMoodRows = 28;
    private const int ReactionMoodColumns = 9;
    private const int ReactionMoodTraitRows = 40;
    private const int ReactionMoodTraitColumns = 2;
    private readonly Dictionary<int, float[][]?> _reactionTables = [];
    private bool _loadedReactionEffects;
    private float[][]? _reactionMoodTraits;
    private float[][]? _reactionMoods;
    private float[][]? _reactionRelationships;

    private static bool ReadRelationshipPoints(ReadOnlySpan<float> row, Span<int> points)
    {
        var total = 0;

        for (var index = 0; index < points.Length; index++)
        {
            points[index] = (int)row[index];
            total = checked(total + points[index]);
        }

        return total != 0;
    }

    private void LoadReactionEffects()
    {
        if (_loadedReactionEffects)
            return;

        _loadedReactionEffects = true;
        _reactionRelationships = ReadActivityTable("jg2_01_02_08.lst", ReactionRelationshipRows, ReactionRelationshipColumns);
        _reactionMoods = ReadActivityTable("jg2_01_01_07.lst", ReactionMoodRows, ReactionMoodColumns);
        _reactionMoodTraits = ReadActivityTable("jg2_00_00_04.lst", ReactionMoodTraitRows, ReactionMoodTraitColumns);
    }

    private static void ObserverReactionRows(Actor actor, (int Seat, CampusSocialRelation Relation) first, (int Seat, CampusSocialRelation Relation) second, Span<bool> rows)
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

        rows.Clear();

        for (var traitId = 0; traitId < traitCount; traitId++)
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
    }

    private static int[] ReactionMoodPoints(float[] moodRowValues, float[][] traits, Func<int, bool> hasTrait)
    {
        const int impulsiveTrait = 16;
        const int impulsiveTraitRow = 17;
        const int passiveTrait = 19;
        const int passiveTraitRow = 20;
        const int arousedAxis = 6;

        ReadOnlySpan<int> moodTraits =
        [
            9,
            10,
            11,
            18,
            12,
            17,
            13,
            14,
            15
        ];

        ReadOnlySpan<int> traitRows =
        [
            10,
            11,
            12,
            19,
            13,
            18,
            14,
            15,
            16
        ];

        var points = new int[moodTraits.Length];

        for (var moodAxis = 0; moodAxis < points.Length; moodAxis++)
        {
            var moodPoint = (int)moodRowValues[moodAxis];

            // Each trait step uses C# float arithmetic before truncating to an integer.
            if (hasTrait(impulsiveTrait))
            {
                float scaledValue = moodPoint * traits[impulsiveTraitRow][0];
                moodPoint = (int)scaledValue;
            }
            else
            {
                int moodAxisTrait = moodTraits[moodAxis];

                if (hasTrait(moodAxisTrait))
                {
                    int traitRow = traitRows[moodAxis];
                    float scaledValue = moodPoint * traits[traitRow][0];
                    moodPoint = (int)scaledValue;
                }

                if (moodAxis == arousedAxis && hasTrait(passiveTrait))
                {
                    float scaledValue = moodPoint * traits[passiveTraitRow][0];
                    moodPoint = (int)scaledValue;
                }
            }

            points[moodAxis] = moodPoint;
        }

        return points;
    }
}