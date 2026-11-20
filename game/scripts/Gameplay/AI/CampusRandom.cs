internal static class CampusRandom
{
    private const int DrawRange = 32768;

    internal static int Draw()
    {
        return Random.Shared.Next(DrawRange);
    }

    internal static float DrawUnit()
    {
        return Draw() * (1f / (DrawRange - 1));
    }
}
