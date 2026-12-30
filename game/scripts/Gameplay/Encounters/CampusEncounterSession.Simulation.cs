namespace AAReborn.Gameplay.Encounters;

internal sealed partial class CampusEncounterSession
{
    private const int MinimumSimulationCost = 30;

    private const int MaximumCompatibility = 999;

    private const float MaximumPreferenceWeight = 4f;
    private const float SimulationRankBonusRate = 0.05f;
    private const float MaximumSimulationDraw = 32767f;

    private static readonly int[] SimulationGroupTickets =
    [
        0,
        0,
        0,
        1,
        1,
        2
    ];

    private static readonly int[] SimulationGroups =
    [
        0,
        0,
        0,
        1,
        1,
        2,
        2,
        2,
        2
    ];

    private int _simulationEnergy;

    internal void Simulate(IReadOnlyList<EncounterStyle> styles, Func<int> draw)
    {
        SimulationSelection? subsequentSelection = null;

        while (AdvanceSimulation(styles, draw, ref subsequentSelection) is not null)
        {
        }
    }

    internal EncounterStyle? AdvanceSimulation(IReadOnlyList<EncounterStyle> styles, Func<int> draw)
    {
        SimulationSelection? subsequentSelection = null;

        return AdvanceSimulation(styles, draw, ref subsequentSelection);
    }

    private EncounterStyle? AdvanceSimulation(IReadOnlyList<EncounterStyle> styles, Func<int> draw, ref SimulationSelection? subsequentSelection)
    {
        Simulated = true;

        if (_finalized || _simulationEnergy <= 0)
            return null;

        EncounterStyle? selected = ChooseStyle(styles, draw, _styleCount == 0, ref subsequentSelection);

        if (selected is null)
            return null;

        _simulationEnergy -= Math.Max(selected.StaminaCost, MinimumSimulationCost);
        EncounterClimaxMode mode = selected.Category >= (int)EncounterStyleCategory.CaressClimax ? StyleClimaxMode(selected) : EncounterClimaxMode.None;

        if (selected.Ending == EncounterEndingOption.InternalOrOutside && selected.Category >= (int)EncounterStyleCategory.CaressClimax)
            mode = (draw() & 1) == 0 ? EncounterClimaxMode.Internal : EncounterClimaxMode.Outside;

        if (mode == EncounterClimaxMode.Internal)
        {
            Participant first = InitiatorIsFirst ? Initiator : Recipient;
            Participant second = InitiatorIsFirst ? Recipient : Initiator;
            RollExpression(first, '責');
            RollExpression(second, '受');
        }

        // 440BD0 rolls before the pose-entry reset in 478E00.
        if (ContactParts(selected) == 0)
            Initiator.ExpressionActive = Recipient.ExpressionActive = false;

        ApplyStyle(selected, InitiatorIsFirst, mode, true);

        return selected;

        void RollExpression(Participant participant, char climaxRole)
        {
            if (!participant.ExpressionActive && (selected.ClimaxRoles.Contains(climaxRole) || selected.ClimaxRoles.Contains('両')) && (draw() & 1) != 0)
                participant.ExpressionActive = true;
        }
    }

    private EncounterStyle? ChooseStyle(IReadOnlyList<EncounterStyle> styles, Func<int> draw, bool isFirstStyle, ref SimulationSelection? subsequentSelection)
    {
        int preferences = Initiator.Preferences | Recipient.Preferences;
        float preferenceWeight = Math.Clamp(_compatibility, 0, MaximumCompatibility) * (MaximumPreferenceWeight / MaximumCompatibility);
        SimulationSelection selection = subsequentSelection ?? BuildSimulationSelection(styles, isFirstStyle);

        if (!isFirstStyle)
            subsequentSelection = selection;

        int[] tickets = selection.Tickets;

        if (tickets.Length == 0)
            return null;

        int group = tickets[draw() % tickets.Length];
        SimulationCandidate[] candidates = selection.Groups[group];

        if (candidates.Length > 1 && !selection.Sorted[group])
        {
            candidates = candidates.OrderByDescending(candidate => candidate.StaminaCost).ToArray();
            selection.Groups[group] = candidates;
            selection.Sorted[group] = true;
        }

        float candidateBonus = candidates.Length * SimulationRankBonusRate;
        float rankBonus = Math.Max(1, candidateBonus);
        float rankStep = rankBonus / candidates.Length;
        const int stackWeightLimit = 256;
        Span<float> weights = candidates.Length <= stackWeightLimit ? stackalloc float[candidates.Length] : new float[candidates.Length];
        float total = 0;

        for (var candidateIndex = 0; candidateIndex < candidates.Length; candidateIndex++)
        {
            float preferred = (candidates[candidateIndex].Style.AuthoredPreferenceMask & preferences) != 0 ? preferenceWeight : 0;
            float rankWeight = rankBonus - rankStep * candidateIndex;
            float candidateWeight = preferred + Math.Max(1, rankWeight);
            total += candidateWeight;
            weights[candidateIndex] = total;
        }

        float selectionThreshold = draw() / MaximumSimulationDraw * total;

        for (var choice = 0; choice < weights.Length; choice++)
        {
            if (selectionThreshold < weights[choice])
                return candidates[choice].Style;
        }

        return candidates[0].Style;
    }

    private SimulationSelection BuildSimulationSelection(IReadOnlyList<EncounterStyle> styles, bool isFirstStyle)
    {
        bool IsEligible(EncounterStyle style) => CanSelectPosition(style) && (uint)style.Category < SimulationGroups.Length && AllowsCategory(style.Category, isFirstStyle);

        var groups = styles.Where(IsEligible).GroupBy(style => SimulationGroups[style.Category]).ToDictionary(group => group.Key, ReadCandidates);

        return new SimulationSelection(groups, SimulationGroupTickets.Where(groups.ContainsKey).ToArray());

        static SimulationCandidate[] ReadCandidates(IGrouping<int, EncounterStyle> group)
        {
            // The original sort reads stamina before the group draw and skips the key for a singleton.
            if (group.Count() == 1)
                return [new SimulationCandidate(group.First(), 0)];

            return group.Select(style => new SimulationCandidate(style, style.StaminaCost)).ToArray();
        }
    }

    private readonly record struct SimulationCandidate(EncounterStyle Style, int StaminaCost);

    private readonly record struct SimulationSelection(Dictionary<int, SimulationCandidate[]> Groups, int[] Tickets)
    {
        internal bool[] Sorted { get; } = new bool[SimulationGroups.Length];
    }
}