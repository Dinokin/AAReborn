internal sealed partial class CampusSocialState
{
    private const int GroupEncounterInsertionLimit = 32;
    private const int GroupEncounterMedianNineMinimum = 42;
    private const int GroupEncounterMedianDivisor = 8;

    private sealed record GroupEncounterCandidate(
        int First,
        int Second,
        int Rank,
        bool Lover);

    private static void SortGroupEncounterTies(GroupEncounterCandidate[] candidates)
    {
        // 5A2BC0 sorts reverse iterators with false < true. The physical vector therefore ends true-first.
        Array.Reverse(candidates);
        if (candidates.Length <= GroupEncounterInsertionLimit)
        {
            InsertGroupEncounterTies(candidates);
        }
        else
        {
            PartitionGroupEncounterTies(candidates);
        }

        Array.Reverse(candidates);
    }

    private static void InsertGroupEncounterTies(GroupEncounterCandidate[] candidates)
    {
        for (int index = 1; index < candidates.Length; index++)
        {
            var value = candidates[index];
            int position = index;
            while (position > 0 && !value.Lover && candidates[position - 1].Lover)
            {
                candidates[position] = candidates[position - 1];
                position--;
            }

            candidates[position] = value;
        }
    }

    private static void GuessGroupEncounterMedian(GroupEncounterCandidate[] candidates, int middle)
    {
        int last = candidates.Length - 1;
        if (candidates.Length >= GroupEncounterMedianNineMinimum)
        {
            int step = candidates.Length / GroupEncounterMedianDivisor;
            int firstStep = step;
            int secondStep = step * 2;
            int middleBefore = middle - step;
            int middleAfter = middle + step;
            int lastBefore = last - step;
            int lastBeforeTwo = last - secondStep;
            SortGroupEncounterMedian(
                candidates,
                0,
                firstStep,
                secondStep);
            SortGroupEncounterMedian(
                candidates,
                middleBefore,
                middle,
                middleAfter);
            SortGroupEncounterMedian(
                candidates,
                lastBeforeTwo,
                lastBefore,
                last);
            SortGroupEncounterMedian(
                candidates,
                firstStep,
                middle,
                lastBefore);
        }
        else
        {
            SortGroupEncounterMedian(
                candidates,
                0,
                middle,
                last);
        }
    }

    private static void SortGroupEncounterMedian(
        GroupEncounterCandidate[] candidates,
        int first,
        int middle,
        int last)
    {
        if (!candidates[middle].Lover && candidates[first].Lover)
        {
            SwapGroupEncounterCandidates(candidates, middle, first);
        }

        if (!candidates[last].Lover && candidates[middle].Lover)
        {
            SwapGroupEncounterCandidates(candidates, last, middle);
        }

        if (!candidates[middle].Lover && candidates[first].Lover)
        {
            SwapGroupEncounterCandidates(candidates, middle, first);
        }
    }

    private static void PartitionGroupEncounterTies(GroupEncounterCandidate[] candidates)
    {
        int count = candidates.Length;
        int middle = count / 2;
        GuessGroupEncounterMedian(candidates, middle);
        int pivotFirst = middle;
        int pivotLast = middle + 1;
        while (pivotFirst > 0 && candidates[pivotFirst - 1].Lover == candidates[pivotFirst].Lover)
        {
            pivotFirst--;
        }

        while (pivotLast < count && candidates[pivotLast].Lover == candidates[pivotFirst].Lover)
        {
            pivotLast++;
        }

        int greaterFirst = pivotLast;
        int lessLast = pivotFirst;
        while (true)
        {
            while (greaterFirst < count)
            {
                if (!candidates[pivotFirst].Lover && candidates[greaterFirst].Lover)
                {
                    greaterFirst++;
                    continue;
                }

                if (!candidates[greaterFirst].Lover && candidates[pivotFirst].Lover)
                {
                    break;
                }

                SwapGroupEncounterCandidates(candidates, pivotLast, greaterFirst);
                pivotLast++;
                greaterFirst++;
            }

            while (lessLast > 0)
            {
                int previous = lessLast - 1;
                if (!candidates[previous].Lover && candidates[pivotFirst].Lover)
                {
                    lessLast--;
                    continue;
                }

                if (!candidates[pivotFirst].Lover && candidates[previous].Lover)
                {
                    break;
                }

                pivotFirst--;
                SwapGroupEncounterCandidates(candidates, pivotFirst, previous);
                lessLast--;
            }

            if (lessLast == 0 && greaterFirst == count)
            {
                // A bool key leaves homogeneous outer ranges. Further native recursion cannot move their equal records.
                return;
            }

            if (lessLast == 0)
            {
                if (pivotLast != greaterFirst)
                {
                    SwapGroupEncounterCandidates(candidates, pivotFirst, pivotLast);
                }

                pivotLast++;
                SwapGroupEncounterCandidates(candidates, pivotFirst, greaterFirst);
                pivotFirst++;
                greaterFirst++;
            }
            else if (greaterFirst == count)
            {
                lessLast--;
                pivotFirst--;
                SwapGroupEncounterCandidates(candidates, lessLast, pivotFirst);
                pivotLast--;
                SwapGroupEncounterCandidates(candidates, pivotFirst, pivotLast);
            }
            else
            {
                lessLast--;
                SwapGroupEncounterCandidates(candidates, greaterFirst, lessLast);
                greaterFirst++;
            }
        }
    }

    private static void SwapGroupEncounterCandidates(GroupEncounterCandidate[] candidates, int first, int second)
    {
        var value = candidates[first];
        candidates[first] = candidates[second];
        candidates[second] = value;
    }
}
