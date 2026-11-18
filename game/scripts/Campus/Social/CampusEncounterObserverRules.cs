// Original 0x590E10, category 1, jg2_01_06_01.lst. Columns are native reaction tokens,
// not conversation action numbers. Selection and settings filters belong to the world planner.
internal static class CampusEncounterObserverRules
{
    private const int TableRows = 136;
    internal static readonly int[] Tokens = [21, 20, 3, 4, 19, 8, 9, 10, 11, 12, 18, 2];

    internal static int[] Evaluate(float[][] table, ReadOnlySpan<bool> rows)
    {
        if (table.Length != TableRows || rows.Length != TableRows || table.Any(
            coefficientRow => coefficientRow.Length != Tokens.Length))
        {
            throw new ArgumentException("Encounter observer coefficients must contain 136 rows and 12 columns.");
        }

        var weights = new int[Tokens.Length];
        for (int reactionColumn = 0; reactionColumn < weights.Length; reactionColumn++)
        {
            float reactionWeight = table[0][reactionColumn];
            for (int ordinaryFactorRow = 1; ordinaryFactorRow <= 76; ordinaryFactorRow++)
            {
                if (rows[ordinaryFactorRow])
                {
                    reactionWeight *= table[ordinaryFactorRow][reactionColumn];
                }
            }

            for (int encounterFactorRow = 82; encounterFactorRow <= 125; encounterFactorRow++)
            {
                if (rows[encounterFactorRow])
                {
                    reactionWeight *= table[encounterFactorRow][reactionColumn];
                }
            }

            for (int lateFactorRow = 129; lateFactorRow <= 135; lateFactorRow++)
            {
                if (rows[lateFactorRow])
                {
                    reactionWeight *= table[lateFactorRow][reactionColumn];
                }
            }

            weights[reactionColumn] = Round(reactionWeight);
        }

        return weights;
    }

    // Native floor for small positive weights, then half-away-from-zero conversion.
    internal static int Round(float weight)
    {
        return CampusAiMath.RoundWeight(weight);
    }
}
