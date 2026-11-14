// 590E10 categories5/6. Ordinary paired conversation is distinct from the
// category1 encounter collector and from native action IDs63/64.
internal static class CampusConversationReactionRules
{
    internal static int[] Evaluate(int category, float[][] table, ReadOnlySpan<bool> rows)
    {
        if (category is not (5 or 6))
        {
            throw new ArgumentOutOfRangeException(nameof(category));
        }

        if (table.Length != 136 || rows.Length != 136 || table.Any(
            row => row.Length != 4))
        {
            throw new ArgumentException("Conversation reactions require136 rows and four native columns.");
        }

        var weights = new int[4];
        for (int column = 0; column < 4; column++)
        {
            float value = table[0][column];
            for (int row = 1; row <= 81; row++)
            {
                if (rows[row])
                {
                    value *= table[row][column];
                }
            }

            if (category == 5)
            {
                for (int row = 103; row <= 104; row++)
                {
                    if (rows[row])
                    {
                        value *= table[row][column];
                    }
                }
            }

            if (rows[122])
            {
                value *= table[122][column];
            }

            if (rows[123])
            {
                value *= table[123][column];
            }

            for (int row = 129; row <= 132; row++)
            {
                if (rows[row])
                {
                    value *= table[row][column];
                }
            }

            weights[column] = CampusAiMath.RoundWeight(value);
        }

        return weights;
    }
}
