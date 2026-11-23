namespace AAReborn.Gameplay.AI;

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

    internal static void Shuffle<T>(IList<T> items, Func<int> draw)
    {
        for (int index = 1; index < items.Count; index++)
        {
            int swapIndex = draw() % (index + 1);
            (items[index], items[swapIndex]) = (items[swapIndex], items[index]);
        }
    }
}
