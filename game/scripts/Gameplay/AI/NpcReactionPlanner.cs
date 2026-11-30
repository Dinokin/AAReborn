using AAReborn.Gameplay.Actions;

namespace AAReborn.Gameplay.AI;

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
                NpcReactionToken.FightIntervention => (int)CampusAction.FightIntervention,
                NpcReactionToken.ContestConversation => (int)CampusAction.ContestConversation,
                NpcReactionToken.ConversationIntervention => (int)CampusAction.ConversationIntervention,
                NpcReactionToken.GoAway => (int)CampusAction.GoAway,
                NpcReactionToken.Insult => (int)CampusAction.Insult,
                NpcReactionToken.Fight => (int)CampusAction.Fight,
                NpcReactionToken.PublicSlap => (int)CampusAction.PublicSlap,
                NpcReactionToken.Gather => (int)CampusAction.GatherAround,
                NpcReactionToken.None or NpcReactionToken.NoneAlternate or NpcReactionToken.Escape or NpcReactionToken.ContestEncounter or NpcReactionToken.StopEncounter or NpcReactionToken.Observe or NpcReactionToken.ObserveAlternate or NpcReactionToken.OutgoingSummons or NpcReactionToken.IncomingSummons or NpcReactionToken.SummonTeacher or NpcReactionToken.Remember or NpcReactionToken.JoinThreeCharacter or NpcReactionToken.AlternatePartner or NpcReactionToken.EncounterGroup => null,
                _ => null
            };
        }
    }
}

internal sealed record NpcReactionCooldown(int Actor, NpcReactionCategory Category, double ElapsedMilliseconds);
internal sealed record NpcReactionMemory(int Actor, int TargetSeat, NpcReactionCategory Category, int? Partner);
internal sealed record NpcReactionCheckpoint(NpcReactionCooldown[] Cooldowns, NpcReactionMemory[] Memories);

// Public-room helpers in5908F0. These are operation tokens, not action IDs.
// Singles3/7 and pairs5/6 retain independent cooldown and memory contracts.
internal sealed class NpcReactionPlanner
{
    private const double SingleReactionDelayMilliseconds = 10000;
    private const double FightReactionDelayMilliseconds = 60000;
    private const double PairReactionDelayMilliseconds = 30000;
    private const int NoRememberedPartner = -1;
    private const int FallbackReactionWeight = 1;
    private readonly Dictionary<(int Actor, int Category), double> _elapsed = [];
    private readonly Dictionary<(int Actor, int TargetSeat), int> _remembered = [];
    private readonly Dictionary<(int Actor, int TargetSeat), int> _rememberedPartners = [];

    internal void Reset()
    {
        _elapsed.Clear();
        _remembered.Clear();
        _rememberedPartners.Clear();
    }

    internal NpcReactionCheckpoint CaptureCheckpoint()
    {
        return new(_elapsed.Select(CaptureCooldown).ToArray(), _remembered.Select(CaptureMemory).ToArray());

        static NpcReactionCooldown CaptureCooldown(KeyValuePair<(int Actor, int Category), double> entry)
        {
            return new(entry.Key.Actor, (NpcReactionCategory)entry.Key.Category, entry.Value);
        }

        NpcReactionMemory CaptureMemory(KeyValuePair<(int Actor, int TargetSeat), int> entry)
        {
            int? partner = _rememberedPartners.TryGetValue(entry.Key, out int rememberedPartner) ? rememberedPartner : null;

            return new(entry.Key.Actor, entry.Key.TargetSeat, (NpcReactionCategory)entry.Value, partner);
        }
    }

    internal void RestoreCheckpoint(NpcReactionCheckpoint checkpoint)
    {
        Reset();
        foreach (var cooldown in checkpoint.Cooldowns)
            _elapsed.Add((cooldown.Actor, (int)cooldown.Category), cooldown.ElapsedMilliseconds);

        foreach (var memory in checkpoint.Memories)
        {
            var key = (memory.Actor, memory.TargetSeat);
            _remembered.Add(key, (int)memory.Category);
            if (memory.Partner is { } partner)
                _rememberedPartners.Add(key, partner);
        }
    }

    // 552FF0 only calls 51B0A0 when the perception union is nonempty.
    // A record is keyed by the first target seat; changing category replaces it.
    internal void Observe(int actor, IReadOnlyCollection<int> perceived)
    {
        if (perceived.Count == 0)
        {
            return;
        }

        foreach (var memoryKey in _remembered.Keys.Where(
            memoryKey => memoryKey.Actor == actor && !perceived.Contains(memoryKey.TargetSeat)).ToArray())
        {
            _remembered.Remove(memoryKey);
            _rememberedPartners.Remove(memoryKey);
        }
    }

    internal int? RememberedCategory(int actor, int targetSeat)
    {
        var memoryKey = (actor, targetSeat);

        return _remembered.TryGetValue(memoryKey, out int category) ? category : null;
    }

    internal bool RemembersPair(
        int actor,
        int targetSeat,
        int partner,
        NpcReactionCategory category)
    {
        if (RememberedCategory(actor, targetSeat) != (int)category)
        {
            return false;
        }
        var memoryKey = (actor, targetSeat);

        return _rememberedPartners.GetValueOrDefault(memoryKey, NoRememberedPartner) == partner;
    }

    internal NpcReactionChoice? Plan(
        int actor,
        int reactionCategory,
        double milliseconds,
        IReadOnlyList<int> candidates,
        Func<int, int[]> evaluate,
        Func<int, int, bool> enabled,
        Func<int> draw)
    {
        if (reactionCategory is not ((int)NpcReactionCategory.Intrusion or (int)NpcReactionCategory.WrongRoom))
        {
            throw new ArgumentOutOfRangeException(nameof(reactionCategory));
        }
        // 593CE0/5948D0 accumulate only when their helper is reached in the priority chain.
        var cooldownKey = (actor, reactionCategory);
        double previousElapsed = _elapsed.GetValueOrDefault(cooldownKey);
        double frameMilliseconds = Math.Max(0, milliseconds);
        double totalMilliseconds = previousElapsed + frameMilliseconds;
        double elapsed = Math.Min(SingleReactionDelayMilliseconds, totalMilliseconds);
        _elapsed[cooldownKey] = elapsed;
        if (elapsed < SingleReactionDelayMilliseconds || candidates.Count == 0)
        {
            return null;
        }

        var used = new bool[candidates.Count];
        for (int attempt = 0; attempt < candidates.Count; attempt++)
        {
            // 4320E0 builds and shuffles the unused-index vector on every draw.
            // One shuffle of the original candidate vector consumes different RNG.
            var untriedCandidateIndices = Enumerable.Range(0, candidates.Count)
                .Where(
                    candidateIndex => !used[candidateIndex])
                .ToArray();
            for (int shuffleIndex = 1; shuffleIndex < untriedCandidateIndices.Length; shuffleIndex++)
            {
                int swap = draw() % (shuffleIndex + 1);
                (untriedCandidateIndices[shuffleIndex], untriedCandidateIndices[swap]) = (untriedCandidateIndices[swap], untriedCandidateIndices[shuffleIndex]);
            }
            int selected = untriedCandidateIndices[0];
            used[selected] = true;
            int targetSeat = candidates[selected];
            if (RememberedCategory(actor, targetSeat) == reactionCategory)
            {
                continue;
            }

            int[] weights = evaluate(targetSeat);
            int[] operationTokens = reactionCategory == (int)NpcReactionCategory.Intrusion ? [(int)NpcReactionToken.GoAway, (int)NpcReactionToken.Insult, (int)NpcReactionToken.PublicSlap, (int)NpcReactionToken.Gather, (int)NpcReactionToken.Remember, (int)NpcReactionToken.Escape] : [(int)NpcReactionToken.Remember, (int)NpcReactionToken.Escape];
            if (weights.Length != operationTokens.Length)
            {
                throw new ArgumentException("Reaction weights do not match the native category columns.", nameof(evaluate));
            }
            // Zero before filtering returns -1 immediately; it does not inspect the next candidate.
            if (weights.Aggregate(
                0,
                (sum, reactionWeight) => unchecked(sum + reactionWeight)) == 0)
            {
                return null;
            }

            var choices = operationTokens.Select(
                (operationToken, weightColumnIndex) => (Token: operationToken, Weight: weights[weightColumnIndex]))
                .Where(
                    choice => choice.Weight != 0 && enabled(choice.Token, targetSeat))
                .ToArray();
            float total = 0;
            foreach (var choice in choices)
            {
                total += choice.Weight;
            }

            float selectionThreshold = CampusRandom.ToUnit(draw()) * total; // 6315D0 draws even for an empty filtered vector.
            float intervalEnd = 0;
            int selectedOperationToken = (int)NpcReactionToken.None;
            foreach (var choice in choices)
            {
                float intervalStart = intervalEnd;
                intervalEnd += choice.Weight;
                if (intervalStart <= selectionThreshold && selectionThreshold <= intervalEnd)
                {
                    selectedOperationToken = choice.Token;
                    break;
                }
            }
            // All category3/7 finalizers have a nonnull target here. Token0 is a
            // successful no-op, not the token18 fallback used by other categories.
            _elapsed[cooldownKey] = 0;
            if (selectedOperationToken == (int)NpcReactionToken.Remember)
            {
                var targetKey = (actor, targetSeat);
                _remembered[targetKey] = reactionCategory;
                _rememberedPartners.Remove(targetKey);
            }

            return new(reactionCategory, selectedOperationToken, targetSeat);
        }

        return null;
    }

    // 5942C0/5945B0: ordinary pair and affection-pair helpers. A memory is
    // directional, and suppression requires BOTH matching reciprocal records.
    internal NpcReactionChoice? PlanPair(
        int actor,
        int reactionCategory,
        double milliseconds,
        IReadOnlyList<(int FirstSeat, int SecondSeat)> candidates,
        Func<(int FirstSeat, int SecondSeat), int[]> evaluate,
        Func<int, (int FirstSeat, int SecondSeat), bool> enabled,
        Func<int, int, int> loveLevel,
        Func<int> draw)
    {
        if (reactionCategory is not ((int)NpcReactionCategory.Fight or (int)NpcReactionCategory.Conversation or (int)NpcReactionCategory.Affection))
        {
            throw new ArgumentOutOfRangeException(nameof(reactionCategory));
        }
        var cooldownKey = (actor, reactionCategory);
        double requiredDelayMilliseconds = reactionCategory == (int)NpcReactionCategory.Fight
            ? FightReactionDelayMilliseconds : PairReactionDelayMilliseconds;
        double previousElapsed = _elapsed.GetValueOrDefault(cooldownKey);
        double frameMilliseconds = Math.Max(0, milliseconds);
        double totalMilliseconds = previousElapsed + frameMilliseconds;
        double elapsed = Math.Min(requiredDelayMilliseconds, totalMilliseconds);
        _elapsed[cooldownKey] = elapsed;
        if (elapsed < requiredDelayMilliseconds || candidates.Count == 0)
        {
            return null;
        }

        var used = new bool[candidates.Count];
        for (int attempt = 0; attempt < candidates.Count; attempt++)
        {
            var untriedCandidateIndices = Enumerable.Range(0, candidates.Count)
                .Where(
                    candidateIndex => !used[candidateIndex])
                .ToArray();
            for (int shuffleIndex = 1; shuffleIndex < untriedCandidateIndices.Length; shuffleIndex++)
            {
                int swap = draw() % (shuffleIndex + 1);
                (untriedCandidateIndices[shuffleIndex], untriedCandidateIndices[swap]) = (untriedCandidateIndices[swap], untriedCandidateIndices[shuffleIndex]);
            }
            int selected = untriedCandidateIndices[0];
            used[selected] = true;
            var pair = candidates[selected];

            bool Remembered(int targetSeat, int partner)
            {
                if (RememberedCategory(actor, targetSeat) != reactionCategory)
                {
                    return false;
                }
                var targetKey = (actor, targetSeat);

                return _rememberedPartners.GetValueOrDefault(targetKey, NoRememberedPartner) == partner;
            }

            if (Remembered(pair.FirstSeat, pair.SecondSeat) && Remembered(pair.SecondSeat, pair.FirstSeat))
            {
                continue;
            }

            int[] weights = evaluate(pair);
            int[] operationTokens = reactionCategory == (int)NpcReactionCategory.Fight ? [(int)NpcReactionToken.Fight, (int)NpcReactionToken.FightIntervention, (int)NpcReactionToken.Observe, (int)NpcReactionToken.Gather, (int)NpcReactionToken.SummonTeacher, (int)NpcReactionToken.Remember, (int)NpcReactionToken.Escape] : [(int)NpcReactionToken.ContestConversation, (int)NpcReactionToken.ConversationIntervention, (int)NpcReactionToken.Remember, (int)NpcReactionToken.Escape];
            if (weights.Length != operationTokens.Length)
            {
                throw new ArgumentException("Pair reaction weights must match native category columns.", nameof(evaluate));
            }

            if (weights.Aggregate(
                0,
                (sum, reactionWeight) => unchecked(sum + reactionWeight)) == 0)
            {
                return null;
            }

            var choices = operationTokens.Select(
                (operationToken, weightColumnIndex) => (Token: operationToken, Weight: weights[weightColumnIndex]))
                .Where(
                    choice => choice.Weight != 0 && enabled(choice.Token, pair))
                .ToList();
            if (reactionCategory == (int)NpcReactionCategory.Affection && choices.Count == 0)
            {
                var rememberFallback = (Token: (int)NpcReactionToken.Remember, Weight: FallbackReactionWeight);
                choices.Add(rememberFallback);
            }
            // 594D20 is before6315D0 and chooses the less-loved member:
            // first.level < second.level returns SECOND, not first.
            int firstLove = loveLevel(actor, pair.FirstSeat);
            int secondLove = loveLevel(actor, pair.SecondSeat);
            int targetSeat = firstLove < secondLove ? pair.SecondSeat : firstLove > secondLove ? pair.FirstSeat :
                draw() % 2 == 0 ? pair.SecondSeat : pair.FirstSeat;
            int otherSeat = targetSeat == pair.FirstSeat ? pair.SecondSeat : pair.FirstSeat;
            float total = 0;
            foreach (var choice in choices)
            {
                total += choice.Weight;
            }

            float selectionThreshold = CampusRandom.ToUnit(draw()) * total;
            float intervalEnd = 0;
            int selectedOperationToken = (int)NpcReactionToken.None;
            foreach (var choice in choices)
            {
                float intervalStart = intervalEnd;
                intervalEnd += choice.Weight;
                if (intervalStart <= selectionThreshold && selectionThreshold <= intervalEnd)
                {
                    selectedOperationToken = choice.Token;
                    break;
                }
            }
            var reactionChoice = new NpcReactionChoice(
                reactionCategory,
                selectedOperationToken,
                targetSeat,
                otherSeat);
            // Category4 token16 has a second target resolver and contact gate
            // inside592D80. Failed dispatch leaves its timer saturated.
            if (reactionCategory != (int)NpcReactionCategory.Fight)
            {
                CompletePairChoice(actor, reactionChoice);
            }

            return reactionChoice;
        }

        return null;
    }

    internal void CompletePairChoice(int actor, NpcReactionChoice choice)
    {
        _elapsed[(actor, choice.Category)] = 0;
        if (choice.Token != (int)NpcReactionToken.Remember || choice.OtherSeat is not { } otherSeat)
        {
            return;
        }

        _remembered[(actor, choice.TargetSeat)] = choice.Category;
        _rememberedPartners[(actor, choice.TargetSeat)] = otherSeat;
    }
}
