using AAReborn.Gameplay.AI;

namespace AAReborn.Gameplay.Encounters;

// Original 0x590E10, category 1, jg2_01_06_01.lst. Columns are native reaction tokens,
// not conversation action numbers. Selection and settings filters belong to the world planner.
internal static class CampusEncounterObserverRules
{
    private const int TableRows = 136;
    internal const int ContinuationColumns = 3;
    private const int EncounterContinuationFilteredWeight = 2;
    private const float EncounterFallbackWeight = 1;
    internal static readonly NpcReactionToken[] Tokens =
    [
        NpcReactionToken.EncounterGroup,
        NpcReactionToken.AlternatePartner,
        NpcReactionToken.ContestEncounter,
        NpcReactionToken.StopEncounter,
        NpcReactionToken.JoinThreeCharacter,
        NpcReactionToken.Observe,
        NpcReactionToken.ObserveAlternate,
        NpcReactionToken.Gather,
        NpcReactionToken.OutgoingSummons,
        NpcReactionToken.IncomingSummons,
        NpcReactionToken.Remember,
        NpcReactionToken.Escape,
    ];

    internal static int? SelectPairOperation(int[] weights, Func<int, bool> enabled, Func<int> draw)
    {
        if (weights.Aggregate(
            0,
            (sum, operationWeight) => unchecked(sum + operationWeight)) == 0)
        {
            return null;
        }

        float total = 0;
        bool hasChoices = false;
        for (int operationColumn = 0; operationColumn < weights.Length; operationColumn++)
        {
            if (!enabled((int)Tokens[operationColumn]))
            {
                weights[operationColumn] = 0;
            }

            total += weights[operationColumn];
            hasChoices |= weights[operationColumn] != 0;
        }
        bool fallback = !hasChoices;
        if (fallback)
        {
            total = EncounterFallbackWeight;
        }

        float roll = CampusRandom.ToUnit(draw()) * total;
        int reactionToken = fallback ? (int)NpcReactionToken.Remember : (int)NpcReactionToken.None;
        if (!fallback && CampusAiMath.FindWeightedIndex(weights, roll) is { } selectedColumn)
            reactionToken = (int)Tokens[selectedColumn];

        return reactionToken;
    }

    internal static int? SelectContinuation(float[][] factors, ReadOnlySpan<bool> rows, Func<bool> isEscapePrevented, Func<int> draw)
    {
        var weights = new int[ContinuationColumns];
        int total = 0;
        for (int operationColumn = 0; operationColumn < weights.Length; operationColumn++)
        {
            float operationWeight = factors[0][operationColumn];
            for (int coefficientRow = 1; coefficientRow < rows.Length; coefficientRow++)
            {
                if (rows[coefficientRow])
                {
                    operationWeight *= factors[coefficientRow][operationColumn];
                }
            }

            weights[operationColumn] = CampusAiMath.RoundWeight(operationWeight);
            total = unchecked(total + weights[operationColumn]);
        }
        if (total == 0)
        {
            return null;
        }

        bool preventEscape = isEscapePrevented();
        float filteredTotal = 0;
        int filteredCount = 0;
        for (int filteredColumn = 0; filteredColumn < weights.Length; filteredColumn++)
        {
            // 593847 compares the weight against2, rather than the selected operation.
            if (preventEscape && weights[filteredColumn] == EncounterContinuationFilteredWeight)
            {
                weights[filteredColumn] = 0;
            }

            filteredTotal += weights[filteredColumn];
            if (weights[filteredColumn] != 0)
            {
                filteredCount++;
            }
        }

        bool fallback = filteredCount == 0;
        float randomTotal = fallback ? 1 : filteredTotal;
        float roll = CampusRandom.ToUnit(draw()) * randomTotal;
        if (fallback)
        {
            return (int)NpcReactionToken.Remember;
        }

        NpcReactionToken[] operations = [NpcReactionToken.Observe, NpcReactionToken.ObserveAlternate, NpcReactionToken.Escape];

        return (int)(CampusAiMath.FindWeightedIndex(weights, roll) is { } selectedColumn ? operations[selectedColumn] : NpcReactionToken.None);
    }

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
