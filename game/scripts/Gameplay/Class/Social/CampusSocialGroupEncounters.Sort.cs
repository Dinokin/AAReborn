namespace AAReborn.Gameplay.Class.Social;

internal sealed partial class CampusSocialState
{
    private const int GroupEncounterInsertionLimit = 32;
    private const int GroupEncounterMedianNineMinimum = 42;
    private const int GroupEncounterMedianDivisor = 8;

    private sealed record GroupEncounterCandidate(
        int InitiatorSeat,
        int RecipientSeat,
        int RelationshipWeight,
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
        for (int candidateIndex = 1; candidateIndex < candidates.Length; candidateIndex++)
        {
            var currentCandidate = candidates[candidateIndex];
            int position = candidateIndex;
            while (position > 0 && !currentCandidate.Lover && candidates[position - 1].Lover)
            {
                candidates[position] = candidates[position - 1];
                position--;
            }

            candidates[position] = currentCandidate;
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
        int firstIndex,
        int middle,
        int last)
    {
        if (!candidates[middle].Lover && candidates[firstIndex].Lover)
        {
            SwapGroupEncounterCandidates(candidates, middle, firstIndex);
        }

        if (!candidates[last].Lover && candidates[middle].Lover)
        {
            SwapGroupEncounterCandidates(candidates, last, middle);
        }

        if (!candidates[middle].Lover && candidates[firstIndex].Lover)
        {
            SwapGroupEncounterCandidates(candidates, middle, firstIndex);
        }
    }

    private static void PartitionGroupEncounterTies(GroupEncounterCandidate[] candidates)
    {
        int candidateCount = candidates.Length;
        int middle = candidateCount / 2;
        GuessGroupEncounterMedian(candidates, middle);
        int pivotFirst = middle;
        int pivotLast = middle + 1;
        while (pivotFirst > 0 && candidates[pivotFirst - 1].Lover == candidates[pivotFirst].Lover)
        {
            pivotFirst--;
        }

        while (pivotLast < candidateCount && candidates[pivotLast].Lover == candidates[pivotFirst].Lover)
        {
            pivotLast++;
        }

        int greaterFirst = pivotLast;
        int lessLast = pivotFirst;
        while (true)
        {
            while (greaterFirst < candidateCount)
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
                int previousIndex = lessLast - 1;
                if (!candidates[previousIndex].Lover && candidates[pivotFirst].Lover)
                {
                    lessLast--;
                    continue;
                }

                if (!candidates[pivotFirst].Lover && candidates[previousIndex].Lover)
                {
                    break;
                }

                pivotFirst--;
                SwapGroupEncounterCandidates(candidates, pivotFirst, previousIndex);
                lessLast--;
            }

            if (lessLast == 0 && greaterFirst == candidateCount)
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
            else if (greaterFirst == candidateCount)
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

    private static void SwapGroupEncounterCandidates(GroupEncounterCandidate[] candidates, int firstIndex, int secondIndex)
    {
        var firstCandidate = candidates[firstIndex];
        candidates[firstIndex] = candidates[secondIndex];
        candidates[secondIndex] = firstCandidate;
    }
}
