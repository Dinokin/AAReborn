namespace AAReborn.Gameplay.AI;

internal static class CampusAiMath
{
    private const float MinimumWeightThreshold = 0.01f;
    private const int MinimumPositiveWeight = 1;
    private const float HalfWeight = 0.5f;

    internal static int RoundWeight(float weight)
    {
        return RoundsUpToMinimumWeight(weight) ? MinimumPositiveWeight : (int)(weight + MathF.CopySign(HalfWeight, weight));
    }

    internal static int RoundWeight(double weight)
    {
        return RoundsUpToMinimumWeight(weight) ? MinimumPositiveWeight : (int)(weight + Math.CopySign(HalfWeight, weight));
    }

    private static bool RoundsUpToMinimumWeight(double weight)
    {
        return weight is >= MinimumWeightThreshold and <= MinimumPositiveWeight;
    }

    internal static int? FindWeightedIndex(ReadOnlySpan<int> weights, float threshold)
    {
        float intervalEnd = 0;
        for (int index = 0; index < weights.Length; index++)
        {
            if (weights[index] == 0)
                continue;

            float intervalStart = intervalEnd;
            intervalEnd += weights[index];
            if (threshold >= intervalStart && threshold <= intervalEnd)
                return index;
        }

        return null;
    }
}
