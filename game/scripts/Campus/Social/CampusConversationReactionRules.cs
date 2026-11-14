// 590E10 categories5/6. Ordinary paired conversation is distinct from the
// category1 encounter collector and from native action IDs63/64.
internal static class CampusConversationReactionRules
{
    private const int TableRows = 136;
    private const int TableColumns = 4;

    internal static int[] Evaluate(int category, float[][] table, ReadOnlySpan<bool> rows)
    {
        if ((NpcReactionCategory)category is not (NpcReactionCategory.Conversation or NpcReactionCategory.Affection))
        {
            throw new ArgumentOutOfRangeException(nameof(category));
        }

        if (table.Length != TableRows || rows.Length != TableRows || table.Any(
            row => row.Length != TableColumns))
        {
            throw new ArgumentException("Conversation reactions require136 rows and four native columns.");
        }

        var weights = new int[TableColumns];
        for (int column = 0; column < TableColumns; column++)
        {
            float value = table[0][column];
            for (int row = 1; row <= 81; row++)
            {
                if (rows[row])
                {
                    value *= table[row][column];
                }
            }

            if ((NpcReactionCategory)category == NpcReactionCategory.Conversation)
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
