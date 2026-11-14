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
            return (NpcReactionToken)Token switch
            {
                NpcReactionToken.Action65 => (int)CampusAction.FightIntervention,
                NpcReactionToken.Action63 => (int)CampusAction.ContestConversation,
                NpcReactionToken.Action64 => (int)CampusAction.ConversationIntervention,
                NpcReactionToken.GoAway => (int)CampusAction.GoAway,
                NpcReactionToken.Insult => (int)CampusAction.Insult,
                NpcReactionToken.Fight => (int)CampusAction.Fight,
                NpcReactionToken.PublicSlap => (int)CampusAction.PublicSlap,
                NpcReactionToken.Gather => (int)CampusAction.GatherAround,
                NpcReactionToken.None or NpcReactionToken.NoneAlternate or NpcReactionToken.Escape or NpcReactionToken.Action66 or NpcReactionToken.Action67 or NpcReactionToken.Observe or NpcReactionToken.ObserveAlternate or NpcReactionToken.OutgoingSummons or NpcReactionToken.IncomingSummons or NpcReactionToken.SummonTeacher or NpcReactionToken.Remember or NpcReactionToken.JoinThreeCharacter or NpcReactionToken.AlternatePartner or NpcReactionToken.EncounterGroup => null,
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
    private const int NoRememberedPartner = -1;
    private const int FallbackReactionWeight = 1;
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
        var key = (actor, target);

        return _remembered.TryGetValue(key, out int category) ? category : null;
    }

    internal bool RemembersPair(
        int actor,
        int target,
        int partner,
        NpcReactionCategory category)
    {
        if (RememberedCategory(actor, target) != (int)category)
        {
            return false;
        }
        var key = (actor, target);

        return _rememberedPartners.GetValueOrDefault(key, NoRememberedPartner) == partner;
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
        if (category is not ((int)NpcReactionCategory.Intrusion or (int)NpcReactionCategory.WrongRoom))
        {
            throw new ArgumentOutOfRangeException(nameof(category));
        }
        // 593CE0/5948D0 accumulate only when their helper is reached in the priority chain.
        var key = (actor, category);
        double previousElapsed = _elapsed.GetValueOrDefault(key);
        double frameMilliseconds = Math.Max(0, milliseconds);
        double totalMilliseconds = previousElapsed + frameMilliseconds;
        double elapsed = Math.Min(SingleReactionDelayMilliseconds, totalMilliseconds);
        _elapsed[key] = elapsed;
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
            int[] tokens = category == (int)NpcReactionCategory.Intrusion ? [(int)NpcReactionToken.GoAway, (int)NpcReactionToken.Insult, (int)NpcReactionToken.PublicSlap, (int)NpcReactionToken.Gather, (int)NpcReactionToken.Remember, (int)NpcReactionToken.Escape] : [(int)NpcReactionToken.Remember, (int)NpcReactionToken.Escape];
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
            int operation = (int)NpcReactionToken.None;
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
            if (operation == (int)NpcReactionToken.Remember)
            {
                var targetKey = (actor, target);
                _remembered[targetKey] = category;
                _rememberedPartners.Remove(targetKey);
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
        if (category is not ((int)NpcReactionCategory.Fight or (int)NpcReactionCategory.Conversation or (int)NpcReactionCategory.Affection))
        {
            throw new ArgumentOutOfRangeException(nameof(category));
        }
        var key = (actor, category);
        double thresholdTime = category == (int)NpcReactionCategory.Fight
            ? FightReactionDelayMilliseconds : PairReactionDelayMilliseconds;
        double previousElapsed = _elapsed.GetValueOrDefault(key);
        double frameMilliseconds = Math.Max(0, milliseconds);
        double totalMilliseconds = previousElapsed + frameMilliseconds;
        double elapsed = Math.Min(thresholdTime, totalMilliseconds);
        _elapsed[key] = elapsed;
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
                if (RememberedCategory(actor, target) != category)
                {
                    return false;
                }
                var targetKey = (actor, target);

                return _rememberedPartners.GetValueOrDefault(targetKey, NoRememberedPartner) == partner;
            }

            if (Remembered(pair.First, pair.Second) && Remembered(pair.Second, pair.First))
            {
                continue;
            }

            int[] weights = evaluate(pair);
            int[] tokens = category == (int)NpcReactionCategory.Fight ? [(int)NpcReactionToken.Fight, (int)NpcReactionToken.Action65, (int)NpcReactionToken.Observe, (int)NpcReactionToken.Gather, (int)NpcReactionToken.SummonTeacher, (int)NpcReactionToken.Remember, (int)NpcReactionToken.Escape] : [(int)NpcReactionToken.Action63, (int)NpcReactionToken.Action64, (int)NpcReactionToken.Remember, (int)NpcReactionToken.Escape];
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
                var fallback = (Token: (int)NpcReactionToken.Remember, Weight: FallbackReactionWeight);
                choices.Add(fallback);
            }
            // 594D20 is before6315D0 and chooses the less-loved member:
            // first.level < second.level returns SECOND, not first.
            int firstLove = loveLevel(actor, pair.First);
            int secondLove = loveLevel(actor, pair.Second);
            int target = firstLove < secondLove ? pair.Second : firstLove > secondLove ? pair.First :
                draw() % 2 == 0 ? pair.Second : pair.First;
            int other = target == pair.First ? pair.Second : pair.First;
            float total = 0;
            foreach (var choice in choices)
            {
                total += choice.Weight;
            }

            float threshold = draw() * NativeUnit * total;
            float end = 0;
            int operation = (int)NpcReactionToken.None;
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
        if (choice.Token != (int)NpcReactionToken.Remember || choice.OtherSeat is not { } other)
        {
            return;
        }

        _remembered[(actor, choice.TargetSeat)] = choice.Category;
        _rememberedPartners[(actor, choice.TargetSeat)] = other;
    }
}
