using System.Numerics;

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
        if (!MaySelectOrdinaryCandidate(inputs.Actor.Seat, evaluation.Target.Seat, inputs.Details) || inputs.Social.AiActivity(evaluation.Target.Seat).IsLunchWithdrawn)
            return 0;

        return CoefficientProduct(_targetFactors, evaluation.Column, RecipientCoefficientRows(evaluation, inputs, attempt), true);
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

    private static float Apply(float currentWeight, float[][] table, int coefficientRow, int coefficientColumn, bool enabled) => enabled ? currentWeight * Factor(table, coefficientRow, coefficientColumn) : currentWeight;

    private static float Factor(float[][] table, int coefficientRow, int coefficientColumn) => (uint)coefficientRow < table.Length && (uint)coefficientColumn < table[coefficientRow].Length ? table[coefficientRow][coefficientColumn] : 0;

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