namespace AAReborn.Gameplay.AI;

internal sealed partial class NpcPlanner
{
    private const float PlannerAcceptanceScale = 100;

    private bool Accepted(float selectedIntervalWidth)
    {
        // 57A3E0/579A30 draw before rejecting a selected zero-width interval.
        float roll = CampusRandom.ToUnit(draw()) * PlannerAcceptanceScale;

        // 57A940..57A958 rejects zero, then rejects only width < roll.
        // Its unordered comparison is distinct from a positive-width gate.
        return selectedIntervalWidth != 0 && !(roll > selectedIntervalWidth);
    }

    private int Pick(IEnumerable<ChoiceWeight> candidates, bool lastAtBoundary = false, bool drawWhenEmpty = false, int fallback = -1) => PickWeighted(candidates, lastAtBoundary, drawWhenEmpty, fallback).Id;

    private WeightedSelection PickWeighted(IEnumerable<ChoiceWeight> candidates, bool lastAtBoundary = false, bool drawWhenEmpty = false, int fallback = -1)
    {
        ChoiceWeight[] choices = candidates as ChoiceWeight[] ?? candidates.Where(static candidate => candidate.Weight > 0).ToArray();

        return PickMaterializedWeights(choices, lastAtBoundary, drawWhenEmpty, fallback);
    }

    private WeightedSelection PickMaterializedWeights(ReadOnlySpan<ChoiceWeight> choices, bool lastAtBoundary = false, bool drawWhenEmpty = false, int fallback = -1)
    {
        float total = 0;

        foreach (ChoiceWeight choice in choices)
        {
            if (choice.Weight > 0)
                total += choice.Weight;
        }

        if (total == 0)
        {
            if (drawWhenEmpty)
                _ = draw();

            return new WeightedSelection(fallback, 0);
        }

        float drawThreshold = CampusRandom.ToUnit(draw()) * total;
        float intervalEnd = 0;
        float selectedWidth = 0;
        int selected = fallback;

        foreach (ChoiceWeight choice in choices)
        {
            if (!(choice.Weight > 0))
                continue;

            float intervalStart = intervalEnd;
            intervalEnd += choice.Weight;

            if (!(drawThreshold >= intervalStart && drawThreshold <= intervalEnd))
                continue;

            // 57A3E0/579A30 accept against the stored float interval's width.
            selectedWidth = intervalEnd - intervalStart;

            if (!lastAtBoundary)
                return new WeightedSelection(choice.Id, selectedWidth);

            selected = choice.Id;
        }

        return new WeightedSelection(selected, selectedWidth);
    }

    internal readonly record struct ChoiceWeight(int Id, float Weight);

    private readonly record struct WeightedSelection(int Id, float Width);
}