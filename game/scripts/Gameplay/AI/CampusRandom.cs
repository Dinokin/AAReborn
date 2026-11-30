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

    internal static int DrawUntriedIndex(bool[] used, Func<int> draw)
    {
        // 4320E0 rebuilds and shuffles the remaining indices for each attempt.
        int[] untried = Enumerable.Range(0, used.Length).Where(index => !used[index]).ToArray();
        Shuffle(untried, draw);
        int selected = untried[0];
        used[selected] = true;

        return selected;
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
