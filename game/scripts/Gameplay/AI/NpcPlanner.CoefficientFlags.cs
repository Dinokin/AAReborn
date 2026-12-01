using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.AI;

internal sealed partial class NpcPlanner
{
    private float ActionWeight(int action, TargetedAttempt attempt, PlanningInputs inputs, bool hasEligibleTriad)
    {
        var rows = ActionCoefficientRows(action, attempt, inputs, hasEligibleTriad);

        return CoefficientProduct(_actionFactors, _columns[action].ActionFactorColumn, rows);
    }

    private float RecipientWeightInWorld(RecipientEvaluation evaluation, PlanningInputs inputs, TargetedAttempt attempt)
    {
        var ((actorSeat, actorRoom), _, details, social) = inputs;
        var target = evaluation.Target;
        if (!MaySelectOrdinaryCandidate(actorSeat, target.Seat, details) || social.AiActivity(target.Seat).IsLunchWithdrawn)
        {
            return 0;
        }

        var coefficientRows = new SortedSet<int>();
        EmitRecipientFlags(coefficientRows, evaluation, inputs, attempt.MoodAxis);
        const int sameRoomLoveThreshold = 29;
        bool aloneWithTargetAndHighLoveCount = actorRoom == target.Room && attempt.Subjects.Count(
            other => other.Seat != actorSeat && other.Room == actorRoom) == 1 &&
            social.RelationshipCount(actorSeat, target.Seat, 0) > sameRoomLoveThreshold;

        AddCoefficientRowIf(coefficientRows, 230, aloneWithTargetAndHighLoveCount);

        return CoefficientProduct(
            _targetFactors,
            evaluation.Column,
            coefficientRows,
            stopAtZero: true);
    }

    // 57E960: NoContactPC keys off candidate identity; NoContactNPC excludes
    // AutoPC actors, which have their own NoContactAutoPC switch.
    private bool MaySelectOrdinaryCandidate(int actor, int candidate, ClassData details)
    {
        bool autoActor = actor == details.PlayerSeat && AutoPlayer;

        return !(candidate == details.PlayerSeat && Setting("disable_npc_to_pc_action")) &&
            !(!autoActor && candidate != details.PlayerSeat && Setting("disable_npc_to_npc_action")) &&
            !(autoActor && Setting("disable_auto_pc_action"));
    }

    private static void AddCoefficientRowIf(SortedSet<int> coefficientRows, int row, bool enabled)
    {
        if (enabled)
        {
            coefficientRows.Add(row);
        }
    }

    // 57A3E0 / 57A970 consume the byte flag array in ascending row order.
    private static float CoefficientProduct(
        float[][] table,
        int column,
        SortedSet<int> coefficientRows,
        bool stopAtZero = false)
    {
        float weight = 1;
        bool applied = false;
        foreach (int row in coefficientRows)
        {
            if (stopAtZero && ((uint)row >= table.Length || (uint)column >= table[row].Length))
            {
                continue;
            }

            weight *= Factor(table, row, column);
            applied = true;
            if (stopAtZero && weight == 0)
            {
                break; // 57AA17..57AA34.
            }
        }

        return stopAtZero && !applied ? 0 : weight;
    }
}
