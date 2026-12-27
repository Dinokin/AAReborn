using AAReborn.Gameplay.Encounters;

namespace AAReborn.Audio.Encounter;

internal sealed class EncounterVoiceTable
{
    private const int AccumulatedConditionBits = 0xFFDF;
    private const EncounterVoiceCondition NamedConditions = (EncounterVoiceCondition)(((int)EncounterVoiceCondition.FemalePair << 1) - 1);

    private readonly Dictionary<int, EncounterVoiceEntry[]> _entriesByKind;
    private readonly int _watchedVoiceKinds;

    internal EncounterVoiceTable(IReadOnlyList<EncounterVoiceEntry> entries)
    {
        _entriesByKind = entries.GroupBy(static entry => entry.Kind).ToDictionary(static group => group.Key, static group => group.ToArray());

        foreach (EncounterVoiceEntry entry in entries)
        {
            if (((entry.NativeConditions ?? EncounterVoiceCondition.None) & EncounterVoiceCondition.BeingWatched) != 0)
                _watchedVoiceKinds |= 1 << entry.Kind;
        }
    }

    internal bool UsesWatchedCondition(int voiceKind) => (_watchedVoiceKinds & (1 << voiceKind)) != 0;

    internal EncounterVoiceEntry? Select(int voiceKindCode, Context context, ISet<int> played, EncounterVoiceEntry? previousVoiceEntry, Func<int> draw)
    {
        if (!_entriesByKind.TryGetValue(voiceKindCode, out EncounterVoiceEntry[]? entries))
            return null;

        const int stackLimit = 256;
        Span<int> matches = entries.Length <= stackLimit ? stackalloc int[entries.Length] : new int[entries.Length];
        int count = Collect(entries, matches, context, played);

        if (count == 0)
            return null;

        // 49AE40 avoids the current expanded record if another candidate is available.
        if (count > 1 && previousVoiceEntry is { SourceRecord: >= 0 })
        {
            var kept = 0;

            foreach (int index in matches[..count])
            {
                if (entries[index].SourceRecord != previousVoiceEntry.SourceRecord)
                    matches[kept++] = index;
            }

            count = kept;
        }

        return entries[matches[(int)((uint)draw() % (uint)count)]];
    }

    internal List<EncounterVoiceEntry> Candidates(int voiceKindCode, Context context, ISet<int> played)
    {
        if (!_entriesByKind.TryGetValue(voiceKindCode, out EncounterVoiceEntry[]? entries))
            return [];

        const int stackLimit = 256;
        Span<int> matches = entries.Length <= stackLimit ? stackalloc int[entries.Length] : new int[entries.Length];
        int count = Collect(entries, matches, context, played);
        var candidates = new List<EncounterVoiceEntry>(count);

        foreach (int index in matches[..count])
            candidates.Add(entries[index]);

        return candidates;
    }

    private static int Collect(EncounterVoiceEntry[] entries, Span<int> matches, Context context, ISet<int> played)
    {
        SelectionTier highestTier = SelectionTier.Ineligible;
        var count = 0;

        for (var index = 0; index < entries.Length; index++)
        {
            SelectionTier tier = GetTier(entries[index], context, played);

            if (tier == SelectionTier.Ineligible || tier < highestTier)
                continue;

            if (tier > highestTier)
            {
                count = 0;
                highestTier = tier;
            }

            matches[count++] = index;
        }

        return count;
    }

    private static SelectionTier GetTier(EncounterVoiceEntry entry, Context context, ISet<int> played)
    {
        bool matchesOrdinaryRequirements = (entry.PartMask == -1 || (entry.PartMask & context.PartMask) != 0) && Match(entry.Kiss, context.Kiss) && Match(entry.PublicSpace, context.PublicSpace) && Match(entry.Preference, context.Preference) && Match(entry.Expression, context.Expression) && Match(entry.Unwilling, context.Unwilling) && (entry.Speed == EncounterSpeedBand.Any || entry.Speed == context.Speed) && (!entry.Once || !played.Contains(entry.SourceRecord));

        if (!matchesOrdinaryRequirements)
            return SelectionTier.Ineligible;

        SelectionTier baseTier = entry.Once ? SelectionTier.Once : SelectionTier.Ordinary;

        if (entry.NativeConditions is not { } required)
            return baseTier;

        // Native event flags are sign-extended from a word before mask overlap.
        int signExtendedEventFlags = unchecked((short)context.EventFlags);

        if (((int)required & signExtendedEventFlags) != 0)
            return SelectionTier.Once;

        EncounterVoiceCondition tested = required & NamedConditions & ~EncounterVoiceCondition.SimultaneousClimax;
        EncounterVoiceCondition active = context.Conditions & ~EncounterVoiceCondition.ExpressionEvent;

        if ((tested & active) != tested)
            return SelectionTier.Ineligible;

        // 49BA94 compares signed SI; bit 0x20 and high flags never accumulate.
        int accumulated = unchecked((short)((int)required & AccumulatedConditionBits));

        return accumulated == (int)required ? SelectionTier.Conditional : baseTier;
    }

    private static bool Match(int expected, bool? actualValue) => expected == (int)EncounterVoiceRequirement.Unspecified || (actualValue.HasValue && expected != (int)EncounterVoiceRequirement.Disabled == actualValue.Value);

    private enum SelectionTier
    {
        Ineligible = 0,
        Ordinary = 1,
        Conditional = 2,
        Once = 3
    }

    internal sealed record Context(int PartMask, EncounterSpeedBand Speed, bool Kiss, bool? PublicSpace, bool? Preference, bool Expression, bool? Unwilling, EncounterVoiceCondition Conditions, EncounterVoiceCondition EventFlags = EncounterVoiceCondition.None);
}