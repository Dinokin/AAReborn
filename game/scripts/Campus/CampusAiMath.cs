internal static class CampusAiMath
{
    internal static int RoundWeight(float weight)
    {
        const float minimumPositiveWeight = 0.01f;
        const float unitWeight = 1f;
        const float halfWeight = 0.5f;

        if (weight >= minimumPositiveWeight && weight <= unitWeight)
        {
            return 1;
        }

        float adjustment = -halfWeight;

        if (weight > 0)
        {
            adjustment = halfWeight;
        }

        float roundedValue = weight + adjustment;

        return (int)roundedValue;
    }
}
