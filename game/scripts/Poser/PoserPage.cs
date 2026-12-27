namespace AAReborn.Poser;

internal sealed record PoserPage(int Chapter, int Number, float Delay, PoserScene Still)
{
    internal const int MaximumNumber = 9999;
    internal const int MaximumDelay = 3600;
    internal const float MinimumDelay = 0.1f;

    internal static PageSpace? FindSpace(List<PoserPage> album, int chapter, int number)
    {
        var index = 0;
        int end = album.Count;

        while (index < end)
        {
            int middle = index + (end - index) / 2;
            PoserPage candidate = album[middle];

            if (candidate.Chapter < chapter || (candidate.Chapter == chapter && candidate.Number < number))
                index = middle + 1;
            else
                end = middle;
        }

        while (index < album.Count && album[index].Chapter == chapter && album[index].Number == number)
        {
            number++;
            index++;
        }

        return number <= MaximumNumber ? new PageSpace(index, number) : null;
    }

    internal readonly record struct PageSpace(int Index, int Number);
}