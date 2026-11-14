// 590E10/category4. Fight reactions omit the sociability and ordinary-pair
// sentiment multipliers; rows126/127 describe the entire room, not perception.
internal static class CampusFightReactionRules
{
    private const int TableRows = 136;
    private const int TableColumns = 7;

    internal static int[] Evaluate(float[][] table, ReadOnlySpan<bool> rows)
    {
        if (table.Length != TableRows || rows.Length != TableRows || table.Any(
            row => row.Length != TableColumns))
        {
            throw new ArgumentException("Fight reactions require136 rows and seven native columns.");
        }

        var result = new int[TableColumns];
        for (int column = 0; column < TableColumns; column++)
        {
            float value = table[0][column];
            for (int row = 1; row <= 53; row++)
            {
                if (rows[row])
                {
                    value *= table[row][column];
                }
            }

            foreach (int row in new[]
            {
                59,
                63,
                64,
                65,
                70
            })
            {
                if (rows[row])
                {
                    value *= table[row][column];
                }
            }

            value *= table[rows[126] ? 126 : 127][column];
            foreach (int row in new[]
            {
                129,
                130,
                131
            })
            {
                if (rows[row])
                {
                    value *= table[row][column];
                }
            }

            result[column] = CampusAiMath.RoundWeight(value);
        }

        return result;
    }

    internal static int RelationshipRow(int token)
    {
        return token switch
        {
            (int)NpcReactionToken.Fight => 17,
            (int)NpcReactionToken.Observe => 18,
            (int)NpcReactionToken.Gather => 19,
            (int)NpcReactionToken.SummonTeacher => 20,
            (int)NpcReactionToken.Remember => 21,
            _ => 22
        };
    }

    internal static int MoodRow(int token)
    {
        return token switch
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
