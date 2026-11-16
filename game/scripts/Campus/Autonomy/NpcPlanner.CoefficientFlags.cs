internal sealed partial class NpcPlanner
{
    private float ActionWeight(
        int action,
        int seat,
        int room,
        CampusPeriod period,
        int mood,
        ClassData details,
        NpcCandidate[] targets,
        IReadOnlyList<NpcCandidate> subjects,
        CampusSocialState social)
    {
        var flags = new SortedSet<int>();
        EmitActionFlags(
            flags,
            action,
            seat,
            room,
            period,
            mood,
            details,
            targets,
            subjects,
            social);

        return CoefficientProduct(_actionFactors, _columns[action].Action, flags);
    }

    private float RecipientWeight(
        int action,
        int column,
        int seat,
        NpcCandidate target,
        int? recipientOfTopic,
        CampusPeriod period,
        int mood,
        ClassData details,
        CampusSocialState social)
    {
        if (!MaySelectOrdinaryCandidate(seat, target.Seat, details) || social.AiActivity(target.Seat).Flag31)
        {
            return 0;
        }

        var flags = new SortedSet<int>();
        EmitRecipientFlags(
            flags,
            action,
            column,
            seat,
            target,
            recipientOfTopic,
            period,
            mood,
            details,
            social);

        return CoefficientProduct(
            _targetFactors,
            column,
            flags,
            stopAtZero: true);
    }

    private float RecipientWeightInWorld(
        int action,
        int column,
        int seat,
        NpcCandidate target,
        int? recipientOfTopic,
        CampusPeriod period,
        int mood,
        ClassData details,
        CampusSocialState social,
        int actorRoom,
        IReadOnlyList<NpcCandidate> population)
    {
        if (!MaySelectOrdinaryCandidate(seat, target.Seat, details) || social.AiActivity(target.Seat).Flag31)
        {
            return 0;
        }

        var flags = new SortedSet<int>();
        EmitRecipientFlags(
            flags,
            action,
            column,
            seat,
            target,
            recipientOfTopic,
            period,
            mood,
            details,
            social);
        const int sameRoomLoveThreshold = 29;
        bool row230Applies = actorRoom == target.Room && population.Count(
            other => other.Seat != seat && other.Room == actorRoom) == 1 &&
            social.RelationshipCount(seat, target.Seat, 0) > sameRoomLoveThreshold;

        Flag(flags, 230, row230Applies);

        return CoefficientProduct(
            _targetFactors,
            column,
            flags,
            stopAtZero: true);
    }

    // 57E960: NoContactPC keys off candidate identity; NoContactNPC excludes
    // AutoPC actors, which have their own NoContactAutoPC switch.
    private static bool MaySelectOrdinaryCandidate(int actor, int candidate, ClassData details)
    {
        bool autoActor = actor == details.PlayerSeat && Setting("pc_auto_mode");

        return !(candidate == details.PlayerSeat && Setting("disable_npc_to_pc_action")) &&
            !(!autoActor && candidate != details.PlayerSeat && Setting("disable_npc_to_npc_action")) &&
            !(autoActor && Setting("disable_auto_pc_action"));
    }

    private static void Flag(SortedSet<int> flags, int row, bool enabled)
    {
        if (enabled)
        {
            flags.Add(row);
        }
    }

    // 57A3E0 / 57A970 consume the byte flag array in ascending row order.
    private static float CoefficientProduct(
        float[][] table,
        int column,
        SortedSet<int> flags,
        bool stopAtZero = false)
    {
        float weight = 1;
        bool applied = false;
        foreach (int row in flags)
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
