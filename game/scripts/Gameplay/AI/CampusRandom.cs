internal static class CampusRandom
{
    private const int DrawRange = 32768;

    internal static int Draw()
    {
        return Random.Shared.Next(DrawRange);
    }

    internal static float DrawUnit()
    {
        return ToUnit(Draw());
    }

    internal static float ToUnit(int draw)
    {
        return draw * (1f / (DrawRange - 1));
    }
}
