using AAReborn.Content.Original;

namespace AAReborn.Audio.Encounter;

internal enum EncounterVoiceKind
{
    Breathing = 0,
    SelfAfter = 1,
    PartnerAfter = 2,
    Insertion = 3,
    Action = 4,
    PartnerBefore = 5,
    SelfBefore = 6,
    BothBefore = 7,
    PartnerClimax = 8,
    SelfClimax = 9,
    BothClimax = 10,
    Splash = 11,
    Preference = 12,
    Interlude = 13
}

internal enum EncounterVoiceSpeed
{
    Any = -1,
    Slow = 0,
    Medium = 1,
    Fast = 2
}

[Flags]
internal enum EncounterVoiceCondition
{
    None = 0,
    FirstInsertionDestination = 0x1,
    ExpressionEvent = 0x2,
    OutsideFinish = 0x4,
    HighLove = 0x8,
    HighCompatibility = 0x10,
    SimultaneousClimax = 0x20,
    SelfRepeatedClimax = 0x40,
    PartnerRepeatedClimax = 0x80,
    UnprotectedInsertion = 0x100,
    LikesInternalFinish = 0x200,
    FemaleLeading = 0x400,
    MaleLeading = 0x800,
    RiskyDay = 0x1000,
    BeingForced = 0x2000,
    AcceptingForced = 0x4000,
    ForcingPartner = 0x8000,
    InternalAllowed = 0x10000,
    WithdrawalRequested = 0x20000,
    BeingWatched = 0x40000,
    VirtueAtMostTwo = 0x80000,
    VirtueAtLeastThree = 0x100000,
    OutsideSexualOrientation = 0x200000,
    FemalePair = 0x400000,
}

internal sealed partial class EncounterVoiceTable
{
    internal enum SelectionTier
    {
        Ineligible = 0,
        Ordinary = 1,
        Conditional = 2,
        Once = 3,
    }

    private enum OptionalFlag
    {
        Unspecified = -1,
        Disabled = 0,
        Enabled = 1,
    }

    internal const float MinimumMediumSpeed = 1;
    internal const float MaximumMediumSpeed = 2.5f;
    private const int AccumulatedConditionBits = 0xFFDF;

    internal sealed record Entry(int Id, string Stem, int Kind, bool Loop, int PartMask, int Priority, bool EqualPriorityInterrupt, int Kiss, int PublicSpace, int Preference, int Expression, int Unwilling, int Speed, bool Once)
    {
        internal int SourceRecord { get; init; } = -1;

        internal EncounterVoiceCondition? NativeConditions { get; init; }

        internal bool IsVariant { get; init; }
    }

    internal sealed record Context(int PartMask, int Speed, bool Kiss, bool? PublicSpace, bool? Preference, bool Expression, bool? Unwilling, IReadOnlyDictionary<string, bool> Conditions, EncounterVoiceCondition EventFlags = EncounterVoiceCondition.None);

    internal IReadOnlyList<Entry> Entries { get; }

    internal EncounterVoiceTable(byte[] voiceTableBytes)
    {
        Entries = OriginalEncounterVoiceCatalog.Read(voiceTableBytes);
    }

    internal Entry? Select(int voiceKindCode, Context context, ISet<int> played, Entry? previousVoiceEntry, Func<int> draw)
    {
        var matches = new List<Entry>();
        var highestTier = SelectionTier.Ineligible;
        foreach (var entry in Entries)
        {
            if (entry.Kind != voiceKindCode)
                continue;

            var tier = GetTier(entry, context, played);
            if (tier == SelectionTier.Ineligible || tier < highestTier)
                continue;

            if (tier > highestTier)
            {
                matches.Clear();
                highestTier = tier;
            }
            matches.Add(entry);
        }
        if (matches.Count == 0)
            return null;

        // 49AE40 avoids the current expanded record if another candidate is available.
        if (matches.Count > 1 && previousVoiceEntry is { SourceRecord: >= 0 })
            matches.RemoveAll(entry => entry.SourceRecord == previousVoiceEntry.SourceRecord);

        return matches[(int)((uint)draw() % (uint)matches.Count)];
    }

    internal static bool CanInterrupt(Entry nextVoice, Entry currentVoice)
    {
        return nextVoice.Priority > currentVoice.Priority || (nextVoice.Priority == currentVoice.Priority && nextVoice.EqualPriorityInterrupt);
    }

    internal static SelectionTier GetTier(Entry entry, Context context, ISet<int> played)
    {
        var matchesOrdinaryRequirements = (entry.PartMask == -1 || (entry.PartMask & context.PartMask) != 0) &&
                                          Match(entry.Kiss, context.Kiss) && Match(entry.PublicSpace, context.PublicSpace) && Match(entry.Preference, context.Preference) && Match(entry.Expression, context.Expression) &&
                                          Match(entry.Unwilling, context.Unwilling) && (entry.Speed == (int)EncounterVoiceSpeed.Any || entry.Speed == context.Speed) && (!entry.Once || !played.Contains(entry.SourceRecord));

        if (!matchesOrdinaryRequirements)
            return SelectionTier.Ineligible;

        var baseTier = entry.Once ? SelectionTier.Once : SelectionTier.Ordinary;
        if (entry.NativeConditions is not { } required)
            return baseTier;

        // Native event flags are sign-extended from a word before mask overlap.
        int signExtendedEventFlags = unchecked((short)context.EventFlags);
        if (((int)required & signExtendedEventFlags) != 0) return SelectionTier.Once;

        foreach (var condition in OriginalEncounterVoiceCatalog.ConditionNames)
        {
            if ((required & condition.Key) == EncounterVoiceCondition.None || condition.Key == EncounterVoiceCondition.SimultaneousClimax)
                continue;

            if (condition.Key == EncounterVoiceCondition.ExpressionEvent || !context.Conditions.TryGetValue(condition.Value, out var conditionSatisfied) || !conditionSatisfied)
                return SelectionTier.Ineligible;
        }

        // 49BA94 compares signed SI; bit 0x20 and high flags never accumulate.
        int accumulated = unchecked((short)((int)required & AccumulatedConditionBits));

        return accumulated == (int)required ? SelectionTier.Conditional : baseTier;
    }

    // 49B590 uses <1, 1..2.5 and >2.5 (float at 73656C).
    internal static int SpeedClass(float speed)
    {
        return speed < MinimumMediumSpeed ? (int)EncounterVoiceSpeed.Slow : speed <= MaximumMediumSpeed ? (int)EncounterVoiceSpeed.Medium : (int)EncounterVoiceSpeed.Fast;
    }

    private static bool Match(int expected, bool? actualValue)
    {
        return expected == (int)OptionalFlag.Unspecified || (actualValue.HasValue && (expected != (int)OptionalFlag.Disabled) == actualValue.Value);
    }
}
