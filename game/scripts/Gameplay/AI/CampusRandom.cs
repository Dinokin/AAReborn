namespace AAReborn.Gameplay.AI;

internal static class CampusRandom
{
    private const int DrawRange = 32768;

    internal static int Draw() => Random.Shared.Next(DrawRange);

    internal static float DrawUnit() => ToUnit(Draw());

    internal static float ToUnit(int draw) => draw * (1f / (DrawRange - 1));

    internal static int DrawUntriedIndex(Span<bool> used, Func<int> draw)
    {
        // 4320E0 rebuilds and shuffles the remaining indices for each attempt.
        const int stackSeatLimit = 64;
        Span<int> untried = used.Length <= stackSeatLimit ? stackalloc int[used.Length] : new int[used.Length];
        var count = 0;

        for (var seat = 0; seat < used.Length; seat++)
        {
            if (!used[seat])
                untried[count++] = seat;
        }

        int selected = untried[..count][FirstShuffledIndex(count, draw)];
        used[selected] = true;

        return selected;
    }

    internal static int FirstShuffledIndex(int count, Func<int> draw)
    {
        var first = 0;

        for (var index = 1; index < count; index++)
        {
            if (draw() % (index + 1) == 0)
                first = index;
        }

        return first;
    }

    internal static void ConsumeShuffleDraws(int count, Func<int> draw)
    {
        for (var index = 1; index < count; index++)
            _ = draw();
    }

    internal static void ShuffleSpan<T>(Span<T> items, Func<int> draw)
    {
        for (var index = 1; index < items.Length; index++)
        {
            int swapIndex = draw() % (index + 1);
            (items[index], items[swapIndex]) = (items[swapIndex], items[index]);
        }
    }

    internal static void Shuffle<T>(IList<T> items, Func<int> draw)
    {
        for (var index = 1; index < items.Count; index++)
        {
            int swapIndex = draw() % (index + 1);
            (items[index], items[swapIndex]) = (items[swapIndex], items[index]);
        }
    }
}