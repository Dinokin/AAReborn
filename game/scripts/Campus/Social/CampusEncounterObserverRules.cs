// Original 0x590E10, category 1, jg2_01_06_01.lst. Columns are native reaction tokens,
// not conversation action numbers. Selection and settings filters belong to the world planner.
internal static class CampusEncounterObserverRules
{
    private const int TableRows = 136;
    internal static readonly int[] Tokens = [21, 20, 3, 4, 19, 8, 9, 10, 11, 12, 18, 2];

    internal static int[] Evaluate(float[][] table, ReadOnlySpan<bool> rows)
    {
        if (table.Length != TableRows || rows.Length != TableRows || table.Any(
            row => row.Length != Tokens.Length))
        {
            throw new ArgumentException("Encounter observer coefficients must contain 136 rows and 12 columns.");
        }

        var weights = new int[Tokens.Length];
        for (int column = 0; column < weights.Length; column++)
        {
            float value = table[0][column];
            for (int row = 1; row <= 76; row++)
            {
                if (rows[row])
                {
                    value *= table[row][column];
                }
            }

            for (int row = 82; row <= 125; row++)
            {
                if (rows[row])
                {
                    value *= table[row][column];
                }
            }

            for (int row = 129; row <= 135; row++)
            {
                if (rows[row])
                {
                    value *= table[row][column];
                }
            }

            weights[column] = Round(value);
        }

        return weights;
    }

    // Native floor for small positive weights, then half-away-from-zero conversion.
    internal static int Round(float value)
    {
        return CampusAiMath.RoundWeight(value);
    }
}
