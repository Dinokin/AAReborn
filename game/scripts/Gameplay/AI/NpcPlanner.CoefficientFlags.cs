using AAReborn.Gameplay.Campus;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.AI;

internal sealed partial class NpcPlanner
{
    private float ActionWeight(
        int action,
        int actorSeat,
        int actorRoom,
        CampusPeriod period,
        int actorMood,
        ClassData details,
        NpcCandidate[] targets,
        IReadOnlyList<NpcCandidate> subjects,
        CampusSocialState social)
    {
        var coefficientRows = new SortedSet<int>();
        EmitActionFlags(
            coefficientRows,
            action,
            actorSeat,
            actorRoom,
            period,
            actorMood,
            details,
            targets,
            subjects,
            social);

        return CoefficientProduct(_actionFactors, _columns[action].ActionFactorColumn, coefficientRows);
    }

    private float RecipientWeight(
        int action,
        int coefficientColumn,
        int actorSeat,
        NpcCandidate target,
        int? recipientOfTopic,
        CampusPeriod period,
        int actorMood,
        ClassData details,
        CampusSocialState social)
    {
        if (!MaySelectOrdinaryCandidate(actorSeat, target.Seat, details) || social.AiActivity(target.Seat).IsLunchWithdrawn)
        {
            return 0;
        }

        var coefficientRows = new SortedSet<int>();
        EmitRecipientFlags(
            coefficientRows,
            action,
            coefficientColumn,
            actorSeat,
            target,
            recipientOfTopic,
            period,
            actorMood,
            details,
            social);

        return CoefficientProduct(
            _targetFactors,
            coefficientColumn,
            coefficientRows,
            stopAtZero: true);
    }

    private float RecipientWeightInWorld(
        int action,
        int coefficientColumn,
        int actorSeat,
        NpcCandidate target,
        int? recipientOfTopic,
        CampusPeriod period,
        int actorMood,
        ClassData details,
        CampusSocialState social,
        int actorRoom,
        IReadOnlyList<NpcCandidate> population)
    {
        if (!MaySelectOrdinaryCandidate(actorSeat, target.Seat, details) || social.AiActivity(target.Seat).IsLunchWithdrawn)
        {
            return 0;
        }

        var coefficientRows = new SortedSet<int>();
        EmitRecipientFlags(
            coefficientRows,
            action,
            coefficientColumn,
            actorSeat,
            target,
            recipientOfTopic,
            period,
            actorMood,
            details,
            social);
        const int sameRoomLoveThreshold = 29;
        bool aloneWithTargetAndHighLoveCount = actorRoom == target.Room && population.Count(
            other => other.Seat != actorSeat && other.Room == actorRoom) == 1 &&
            social.RelationshipCount(actorSeat, target.Seat, 0) > sameRoomLoveThreshold;

        AddCoefficientRowIf(coefficientRows, 230, aloneWithTargetAndHighLoveCount);

        return CoefficientProduct(
            _targetFactors,
            coefficientColumn,
            coefficientRows,
            stopAtZero: true);
    }

    // 57E960: NoContactPC keys off candidate identity; NoContactNPC excludes
    // AutoPC actors, which have their own NoContactAutoPC switch.
    private static bool MaySelectOrdinaryCandidate(int actor, int candidate, ClassData details)
    {
        bool autoActor = actor == details.PlayerSeat && GameSession.EffectiveAutoPlayer;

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
