internal readonly record struct NpcReactionChoice(
    int Category,
    int Token,
    int TargetSeat,
    int? OtherSeat = null)
{
    internal int? Action
    {
        get
        {
            return Token switch
            {
                5 => 65,
                6 => 63,
                7 => 64,
                14 => 50,
                15 => 33,
                16 => 34,
                17 => 83,
                10 => 62,
                _ => null
            };
        }
    }
}

// Public-room helpers in5908F0. These are operation tokens, not action IDs.
// Singles3/7 and pairs5/6 retain independent cooldown and memory contracts.
internal sealed class NpcReactionPlanner
{
    private const double SingleReactionDelayMilliseconds = 10000;
    private const double FightReactionDelayMilliseconds = 60000;
    private const double PairReactionDelayMilliseconds = 30000;
    private static readonly float NativeUnit = BitConverter.Int32BitsToSingle(0x38000100);
    private readonly Dictionary<(int Actor, int Category), double> _elapsed = [];
    private readonly Dictionary<(int Actor, int Target), int> _remembered = [];
    private readonly Dictionary<(int Actor, int Target), int> _rememberedPartners = [];

    internal void Reset()
    {
        _elapsed.Clear();
        _remembered.Clear();
        _rememberedPartners.Clear();
    }

    // 552FF0 only calls 51B0A0 when the perception union is nonempty.
    // A record is keyed by the first target seat; changing category replaces it.
    internal void Observe(int actor, IReadOnlyCollection<int> perceived)
    {
        if (perceived.Count == 0)
        {
            return;
        }

        foreach (var key in _remembered.Keys.Where(
            key => key.Actor == actor && !perceived.Contains(key.Target)).ToArray())
        {
            _remembered.Remove(key);
            _rememberedPartners.Remove(key);
        }
    }

    internal int? RememberedCategory(int actor, int target)
    {
        return _remembered.TryGetValue((actor, target), out int category) ? category : null;
    }

    internal NpcReactionChoice? Plan(
        int actor,
        int category,
        double milliseconds,
        IReadOnlyList<int> candidates,
        Func<int, int[]> evaluate,
        Func<int, int, bool> enabled,
        Func<int> draw)
    {
        if (category != (int)NpcReactionCategory.Intrusion && category != (int)NpcReactionCategory.WrongRoom)
        {
            throw new ArgumentOutOfRangeException(nameof(category));
        }
        // 593CE0/5948D0 accumulate only when their helper is reached in the priority chain.
        var key = (actor, category);
        double elapsed = _elapsed[key] = Math.Min(SingleReactionDelayMilliseconds, _elapsed.GetValueOrDefault(key) + Math.Max(0, milliseconds));
        if (elapsed < SingleReactionDelayMilliseconds || candidates.Count == 0)
        {
            return null;
        }

        var used = new bool[candidates.Count];
        for (int attempt = 0; attempt < candidates.Count; attempt++)
        {
            // 4320E0 builds and shuffles the unused-index vector on every draw.
            // One shuffle of the original candidate vector consumes different RNG.
            var unused = Enumerable.Range(0, candidates.Count)
                .Where(
                    index => !used[index])
                .ToArray();
            for (int index = 1; index < unused.Length; index++)
            {
                int swap = draw() % (index + 1);
                (unused[index], unused[swap]) = (unused[swap], unused[index]);
            }
            int selected = unused[0];
            used[selected] = true;
            int target = candidates[selected];
            if (RememberedCategory(actor, target) == category)
            {
                continue;
            }

            int[] weights = evaluate(target);
            int[] tokens = category == (int)NpcReactionCategory.Intrusion ? [14, 15, 17, 10, 18, 2] : [18, 2];
            if (weights.Length != tokens.Length)
            {
                throw new ArgumentException("Reaction weights do not match the native category columns.", nameof(evaluate));
            }
            // Zero before filtering returns -1 immediately; it does not inspect the next candidate.
            if (weights.Aggregate(
                0,
                (sum, weight) => unchecked(sum + weight)) == 0)
            {
                return null;
            }

            var choices = tokens.Select(
                (token, index) => (Token: token, Weight: weights[index]))
                .Where(
                    choice => choice.Weight != 0 && enabled(choice.Token, target))
                .ToArray();
            float total = 0;
            foreach (var choice in choices)
            {
                total += choice.Weight;
            }

            float threshold = draw() * NativeUnit * total; // 6315D0 draws even for an empty filtered vector.
            float end = 0;
            int operation = 0;
            foreach (var choice in choices)
            {
                float start = end;
                end += choice.Weight;
                if (start <= threshold && threshold <= end)
                {
                    operation = choice.Token;
                    break;
                }
            }
            // All category3/7 finalizers have a nonnull target here. Token0 is a
            // successful no-op, not the token18 fallback used by other categories.
            _elapsed[key] = 0;
            if (operation == 18)
            {
                _remembered[(actor, target)] = category;
                _rememberedPartners.Remove((actor, target));
            }

            return new(category, operation, target);
        }

        return null;
    }

    // 5942C0/5945B0: ordinary pair and affection-pair helpers. A memory is
    // directional, and suppression requires BOTH matching reciprocal records.
    internal NpcReactionChoice? PlanPair(
        int actor,
        int category,
        double milliseconds,
        IReadOnlyList<(int First, int Second)> candidates,
        Func<(int First, int Second), int[]> evaluate,
        Func<int, (int First, int Second), bool> enabled,
        Func<int, int, int> loveLevel,
        Func<int> draw)
    {
        if (category != (int)NpcReactionCategory.Fight && category != (int)NpcReactionCategory.Conversation &&
            category != (int)NpcReactionCategory.Affection)
        {
            throw new ArgumentOutOfRangeException(nameof(category));
        }
        var key = (actor, category);
        double thresholdTime = category == (int)NpcReactionCategory.Fight
            ? FightReactionDelayMilliseconds : PairReactionDelayMilliseconds;
        double elapsed = _elapsed[key] = Math.Min(thresholdTime, _elapsed.GetValueOrDefault(key) + Math.Max(0, milliseconds));
        if (elapsed < thresholdTime || candidates.Count == 0)
        {
            return null;
        }

        var used = new bool[candidates.Count];
        for (int attempt = 0; attempt < candidates.Count; attempt++)
        {
            var unused = Enumerable.Range(0, candidates.Count)
                .Where(
                    index => !used[index])
                .ToArray();
            for (int index = 1; index < unused.Length; index++)
            {
                int swap = draw() % (index + 1);
                (unused[index], unused[swap]) = (unused[swap], unused[index]);
            }
            int selected = unused[0];
            used[selected] = true;
            var pair = candidates[selected];

            bool Remembered(int target, int partner)
            {
                return RememberedCategory(actor, target) == category &&
                _rememberedPartners.GetValueOrDefault((actor, target), -1) == partner;
            }

            if (Remembered(pair.First, pair.Second) && Remembered(pair.Second, pair.First))
            {
                continue;
            }

            int[] weights = evaluate(pair);
            int[] tokens = category == (int)NpcReactionCategory.Fight ? [16, 5, 8, 10, 13, 18, 2] : [6, 7, 18, 2];
            if (weights.Length != tokens.Length)
            {
                throw new ArgumentException("Pair reaction weights must match native category columns.", nameof(evaluate));
            }

            if (weights.Aggregate(
                0,
                (sum, weight) => unchecked(sum + weight)) == 0)
            {
                return null;
            }

            var choices = tokens.Select(
                (token, index) => (Token: token, Weight: weights[index]))
                .Where(
                    choice => choice.Weight != 0 && enabled(choice.Token, pair))
                .ToList();
            if (category == (int)NpcReactionCategory.Affection && choices.Count == 0)
            {
                choices.Add((18, 1));
            }
            // 594D20 is before6315D0 and chooses the less-loved member:
            // first.level < second.level returns SECOND, not first.
            int firstLove = loveLevel(actor, pair.First), secondLove = loveLevel(actor, pair.Second);
            int target = firstLove < secondLove ? pair.Second : firstLove > secondLove ? pair.First :
                draw() % 2 == 0 ? pair.Second : pair.First;
            int other = target == pair.First ? pair.Second : pair.First;
            float total = 0;
            foreach (var choice in choices)
            {
                total += choice.Weight;
            }

            float threshold = draw() * NativeUnit * total, end = 0;
            int operation = 0;
            foreach (var choice in choices)
            {
                float start = end;
                end += choice.Weight;
                if (start <= threshold && threshold <= end)
                {
                    operation = choice.Token;
                    break;
                }
            }
            var result = new NpcReactionChoice(
                category,
                operation,
                target,
                other);
            // Category4 token16 has a second target resolver and contact gate
            // inside592D80. Failed dispatch leaves its timer saturated.
            if (category != (int)NpcReactionCategory.Fight)
            {
                CompletePairChoice(actor, result);
            }

            return result;
        }

        return null;
    }

    internal void CompletePairChoice(int actor, NpcReactionChoice choice)
    {
        _elapsed[(actor, choice.Category)] = 0;
        if (choice.Token != 18 || choice.OtherSeat is not { } other)
        {
            return;
        }

        _remembered[(actor, choice.TargetSeat)] = choice.Category;
        _rememberedPartners[(actor, choice.TargetSeat)] = other;
    }
}
