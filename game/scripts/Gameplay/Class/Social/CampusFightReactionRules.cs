using AAReborn.Gameplay.AI;

namespace AAReborn.Gameplay.Class.Social;

// 590E10/category4. Fight reactions omit the sociability and ordinary-pair
// sentiment multipliers; rows126/127 describe the entire room, not perception.
internal static class CampusFightReactionRules
{
    private const int TableRows = 136;
    private const int TableColumns = 7;

    internal static int[] Evaluate(float[][] table, ReadOnlySpan<bool> rows)
    {
        if (table.Length != TableRows || rows.Length != TableRows || table.Any(
            coefficientRow => coefficientRow.Length != TableColumns))
        {
            throw new ArgumentException("Fight reactions require136 rows and seven native columns.");
        }

        var reactionWeights = new int[TableColumns];
        for (int reactionColumn = 0; reactionColumn < TableColumns; reactionColumn++)
        {
            float reactionWeight = table[0][reactionColumn];
            for (int ordinaryFactorRow = 1; ordinaryFactorRow <= 53; ordinaryFactorRow++)
            {
                if (rows[ordinaryFactorRow])
                {
                    reactionWeight *= table[ordinaryFactorRow][reactionColumn];
                }
            }

            foreach (int relationshipFactorRow in new[]
            {
                59,
                63,
                64,
                65,
                70
            })
            {
                if (rows[relationshipFactorRow])
                {
                    reactionWeight *= table[relationshipFactorRow][reactionColumn];
                }
            }

            reactionWeight *= table[rows[126] ? 126 : 127][reactionColumn];
            foreach (int lateFactorRow in new[]
            {
                129,
                130,
                131
            })
            {
                if (rows[lateFactorRow])
                {
                    reactionWeight *= table[lateFactorRow][reactionColumn];
                }
            }

            reactionWeights[reactionColumn] = CampusAiMath.RoundWeight(reactionWeight);
        }

        return reactionWeights;
    }

    internal static int RelationshipRow(int reactionToken)
    {
        return reactionToken switch
        {
            (int)NpcReactionToken.Fight => 17,
            (int)NpcReactionToken.Observe => 18,
            (int)NpcReactionToken.Gather => 19,
            (int)NpcReactionToken.SummonTeacher => 20,
            (int)NpcReactionToken.Remember => 21,
            _ => 22
        };
    }

    internal static int MoodRow(int reactionToken)
    {
        return reactionToken switch
        {
            (int)NpcReactionToken.Fight => 20,
            (int)NpcReactionToken.Observe => 21,
            (int)NpcReactionToken.Gather => 22,
            (int)NpcReactionToken.SummonTeacher => 23,
            (int)NpcReactionToken.Remember => 24,
            _ => 25
        };
    }
}
