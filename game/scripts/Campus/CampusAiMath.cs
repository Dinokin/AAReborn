internal static class CampusAiMath
{
    internal static int RoundWeight(float value)
    {
        const float minimumPositiveWeight = 0.01f;
        const float unitWeight = 1f;
        const float halfWeight = 0.5f;

        if (value >= minimumPositiveWeight && value <= unitWeight)
        {
            return 1;
        }

        float adjustment = -halfWeight;

        if (value > 0)
        {
            adjustment = halfWeight;
        }

        float roundedValue = value + adjustment;

        return (int)roundedValue;
    }
}
