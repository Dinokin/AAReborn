namespace AAReborn.Gameplay.AI;

// 590E10 categories3/7. Keep the native raw clothing-byte domain separate
// from wardrobe/outfit indices. 574B80 restores byte42=1 on ordinary room entry.
internal static class CampusIntrusionReactionRules
{
    private const int TableRows = 136;
    private const int IntrusionColumns = 6;
    private const int WrongRoomColumns = 2;

    internal static int[] Evaluate(int reactionCategory, float[][] table, ReadOnlySpan<bool> rows)
    {
        int reactionColumnCount = reactionCategory switch
        {
            (int)NpcReactionCategory.Intrusion => IntrusionColumns,
            (int)NpcReactionCategory.WrongRoom => WrongRoomColumns,
            _ => throw new ArgumentOutOfRangeException(nameof(reactionCategory))
        };

        if (table.Length != TableRows || rows.Length != TableRows)
            throw new ArgumentException("Intrusion reaction coefficients must contain 136 rows and the native column count.");

        var weights = new int[reactionColumnCount];

        for (var reactionColumn = 0; reactionColumn < reactionColumnCount; reactionColumn++)
        {
            float reactionWeight = table[0][reactionColumn];

            for (var ordinaryFactorRow = 1; ordinaryFactorRow <= 106; ordinaryFactorRow++)
            {
                if (rows[ordinaryFactorRow])
                    reactionWeight *= table[ordinaryFactorRow][reactionColumn];
            }

            for (var intermediateFactorRow = 113; intermediateFactorRow <= 117; intermediateFactorRow++)
            {
                if (rows[intermediateFactorRow])
                    reactionWeight *= table[intermediateFactorRow][reactionColumn];
            }

            if ((NpcReactionCategory)reactionCategory == NpcReactionCategory.WrongRoom)
            {
                for (var wrongRoomFactorRow = 120; wrongRoomFactorRow <= 121; wrongRoomFactorRow++)
                {
                    if (rows[wrongRoomFactorRow])
                        reactionWeight *= table[wrongRoomFactorRow][reactionColumn];
                }
            }
            else
            {
                if (rows[122])
                    reactionWeight *= table[122][reactionColumn];

                if (rows[128])
                    reactionWeight *= table[128][reactionColumn];

                for (var intrusionLateFactorRow = 129; intrusionLateFactorRow <= 131; intrusionLateFactorRow++)
                {
                    if (rows[intrusionLateFactorRow])
                        reactionWeight *= table[intrusionLateFactorRow][reactionColumn];
                }
            }

            // The comparison literal at7363DC is float32 0x3C23D70A.
            weights[reactionColumn] = CampusAiMath.RoundWeight(reactionWeight);
        }

        return weights;
    }
}