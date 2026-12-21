using System.Numerics;
using AAReborn.Gameplay.Class;
using AAReborn.Gameplay.Class.Social;

namespace AAReborn.Gameplay.AI;

internal sealed partial class NpcPlanner
{
    private float ActionWeight(int action, TargetedAttempt attempt, PlanningInputs inputs, bool hasEligibleTriad)
    {
        CoefficientRows rows = ActionCoefficientRows(action, attempt, inputs, hasEligibleTriad);

        return CoefficientProduct(_actionFactors, _columns[action].ActionFactorColumn, rows);
    }

    private float RecipientWeightInWorld(RecipientEvaluation evaluation, PlanningInputs inputs, TargetedAttempt attempt)
    {
        ((int actorSeat, int actorRoom), _, ClassData details, CampusSocialState social) = inputs;
        NpcCandidate target = evaluation.Target;

        if (!MaySelectOrdinaryCandidate(actorSeat, target.Seat, details) || social.AiActivity(target.Seat).IsLunchWithdrawn)
            return 0;

        var coefficientRows = new CoefficientRows();
        EmitRecipientFlags(coefficientRows, evaluation, inputs, attempt.MoodAxis);
        const int sameRoomLoveThreshold = 29;
        bool aloneWithTargetAndHighLoveCount = actorRoom == target.Room && attempt.RoomPeers == 1 && social.RelationshipCount(actorSeat, target.Seat, 0) > sameRoomLoveThreshold;

        AddCoefficientRowIf(coefficientRows, 230, aloneWithTargetAndHighLoveCount);

        return CoefficientProduct(_targetFactors, evaluation.Column, coefficientRows, true);
    }

    // 57E960: NoContactPC keys off candidate identity; NoContactNPC excludes
    // AutoPC actors, which have their own NoContactAutoPC switch.
    private bool MaySelectOrdinaryCandidate(int actor, int candidate, ClassData details)
    {
        bool autoActor = actor == details.PlayerSeat && AutoPlayer;

        return !(candidate == details.PlayerSeat && Setting("disable_npc_to_pc_action")) && !(!autoActor && candidate != details.PlayerSeat && Setting("disable_npc_to_npc_action")) && !(autoActor && Setting("disable_auto_pc_action"));
    }

    private static void AddCoefficientRowIf(CoefficientRows coefficientRows, int row, bool enabled)
    {
        if (enabled)
            coefficientRows.Add(row);
    }

    // 57A3E0 / 57A970 consume the byte flag array in ascending row order.
    private static float CoefficientProduct(float[][] table, int column, CoefficientRows coefficientRows, bool stopAtZero = false)
    {
        float weight = 1;
        var applied = false;

        foreach (int row in coefficientRows)
        {
            if (stopAtZero && ((uint)row >= table.Length || (uint)column >= table[row].Length))
                continue;

            weight *= Factor(table, row, column);
            applied = true;

            if (stopAtZero && weight == 0)
                break; // 57AA17..57AA34.
        }

        return stopAtZero && !applied ? 0 : weight;
    }

    private sealed class CoefficientRows
    {
        private const int BitsPerWord = sizeof(ulong) * 8;
        private const int CommonWords = 6;
        private ulong[] _words = new ulong[CommonWords];

        internal void Add(int row)
        {
            int word = row / BitsPerWord;

            if (word >= _words.Length)
                Array.Resize(ref _words, word + 1);

            _words[word] |= 1UL << row;
        }

        internal void Merge(CoefficientRows other)
        {
            if (other._words.Length > _words.Length)
                Array.Resize(ref _words, other._words.Length);

            for (var word = 0; word < other._words.Length; word++)
                _words[word] |= other._words[word];
        }

        public Enumerator GetEnumerator() => new(_words);

        internal struct Enumerator(ulong[] words)
        {
            private int _word = -1;
            private ulong _remaining;
            public int Current { get; private set; }

            public bool MoveNext()
            {
                while (_remaining == 0)
                {
                    if (++_word == words.Length)
                        return false;

                    _remaining = words[_word];
                }

                Current = _word * BitsPerWord + BitOperations.TrailingZeroCount(_remaining);
                _remaining &= _remaining - 1;

                return true;
            }
        }
    }
}