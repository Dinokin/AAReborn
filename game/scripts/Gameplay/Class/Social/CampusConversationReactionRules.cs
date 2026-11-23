using AAReborn.Gameplay.AI;

namespace AAReborn.Gameplay.Class.Social;

// 590E10 categories5/6. Ordinary paired conversation is distinct from the
// category1 encounter collector and from native action IDs63/64.
internal static class CampusConversationReactionRules
{
    private const int TableRows = 136;
    private const int TableColumns = 4;

    internal static int[] Evaluate(int reactionCategory, float[][] table, ReadOnlySpan<bool> rows)
    {
        if ((NpcReactionCategory)reactionCategory is not (NpcReactionCategory.Conversation or NpcReactionCategory.Affection))
        {
            throw new ArgumentOutOfRangeException(nameof(reactionCategory));
        }

        if (table.Length != TableRows || rows.Length != TableRows || table.Any(
            coefficientRow => coefficientRow.Length != TableColumns))
        {
            throw new ArgumentException("Conversation reactions require136 rows and four native columns.");
        }

        var weights = new int[TableColumns];
        for (int reactionColumn = 0; reactionColumn < TableColumns; reactionColumn++)
        {
            float reactionWeight = table[0][reactionColumn];
            for (int ordinaryFactorRow = 1; ordinaryFactorRow <= 81; ordinaryFactorRow++)
            {
                if (rows[ordinaryFactorRow])
                {
                    reactionWeight *= table[ordinaryFactorRow][reactionColumn];
                }
            }

            if ((NpcReactionCategory)reactionCategory == NpcReactionCategory.Conversation)
            {
                for (int clothingFactorRow = 103; clothingFactorRow <= 104; clothingFactorRow++)
                {
                    if (rows[clothingFactorRow])
                    {
                        reactionWeight *= table[clothingFactorRow][reactionColumn];
                    }
                }
            }

            if (rows[122])
            {
                reactionWeight *= table[122][reactionColumn];
            }

            if (rows[123])
            {
                reactionWeight *= table[123][reactionColumn];
            }

            for (int lateFactorRow = 129; lateFactorRow <= 132; lateFactorRow++)
            {
                if (rows[lateFactorRow])
                {
                    reactionWeight *= table[lateFactorRow][reactionColumn];
                }
            }

            weights[reactionColumn] = CampusAiMath.RoundWeight(reactionWeight);
        }

        return weights;
    }
}
