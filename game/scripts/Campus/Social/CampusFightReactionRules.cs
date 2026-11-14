// 590E10/category4. Fight reactions omit the sociability and ordinary-pair
// sentiment multipliers; rows126/127 describe the entire room, not perception.
internal static class CampusFightReactionRules
{
    internal static int[] Evaluate(float[][] table, ReadOnlySpan<bool> rows)
    {
        if (table.Length != 136 || rows.Length != 136 || table.Any(
            row => row.Length != 7))
        {
            throw new ArgumentException("Fight reactions require136 rows and seven native columns.");
        }

        var result = new int[7];
        for (int column = 0; column < 7; column++)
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
            16 => 17,
            8 => 18,
            10 => 19,
            13 => 20,
            18 => 21,
            _ => 22
        };
    }

    internal static int MoodRow(int token)
    {
        return token switch
        {
            16 => 20,
            8 => 21,
            10 => 22,
            13 => 23,
            18 => 24,
            _ => 25
        };
    }
}
