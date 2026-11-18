using System.Globalization;
using System.Text;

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

internal sealed class EncounterVoiceTable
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
    private const int TableCodePage = 932;
    private const int MinimumColumnCount = 15;
    private const int MaximumVariants = 1000;
    private const int AccumulatedConditionBits = 0xFFDF;
    // UTF-16 native type array 7274B0; parsed by 499110, selected by 49AE40.
    private static readonly string[] Kinds = ["呼吸", "自後", "相後", "挿入", "行為", "相前", "自前", "両前", "相絶", "自絶", "両絶", "精浴", "嗜好", "好間"];
    private static readonly Dictionary<EncounterVoiceCondition, string> ConditionNames = new()
    {
        [EncounterVoiceCondition.FirstInsertionDestination] = "初挿入先",
        [EncounterVoiceCondition.ExpressionEvent] = "アヘる時",
        [EncounterVoiceCondition.OutsideFinish] = "外出しSTG中",
        [EncounterVoiceCondition.HighLove] = "愛高",
        [EncounterVoiceCondition.HighCompatibility] = "H相性高",
        [EncounterVoiceCondition.SimultaneousClimax] = "同時絶頂",
        [EncounterVoiceCondition.SelfRepeatedClimax] = "自分連続絶頂",
        [EncounterVoiceCondition.PartnerRepeatedClimax] = "相手連続絶頂",
        [EncounterVoiceCondition.UnprotectedInsertion] = "生挿入",
        [EncounterVoiceCondition.LikesInternalFinish] = "中出し好き",
        [EncounterVoiceCondition.FemaleLeading] = "女主導",
        [EncounterVoiceCondition.MaleLeading] = "男主導",
        [EncounterVoiceCondition.RiskyDay] = "危険日",
        [EncounterVoiceCondition.BeingForced] = "やられる",
        [EncounterVoiceCondition.AcceptingForced] = "やられ許容",
        [EncounterVoiceCondition.ForcingPartner] = "やってる",
        [EncounterVoiceCondition.InternalAllowed] = "中出しOK",
        [EncounterVoiceCondition.WithdrawalRequested] = "外出しお願い",
        [EncounterVoiceCondition.BeingWatched] = "見られてる",
        [EncounterVoiceCondition.VirtueAtMostTwo] = "貞操Lv2以下",
        [EncounterVoiceCondition.VirtueAtLeastThree] = "貞操Lv3以上",
        [EncounterVoiceCondition.OutsideSexualOrientation] = "非性愛対象",
        [EncounterVoiceCondition.FemalePair] = "女同士",
    };
    internal sealed record Entry(
        int Id,
        string Stem,
        int Kind,
        bool Loop,
        int PartMask,
        int Priority,
        bool EqualPriorityInterrupt,
        int Kiss,
        int PublicSpace,
        int Preference,
        int Expression,
        int Unwilling,
        int Speed,
        bool Once,
        string[] Conditions)
    {
        internal int SourceRecord { get; init; } = -1;

        internal EncounterVoiceCondition? NativeConditions
        {
            get; init;
        }
    }

    internal sealed record Context(
        int PartMask,
        int Speed,
        bool Kiss,
        bool? PublicSpace,
        bool? Preference,
        bool Expression,
        bool? Unwilling,
        IReadOnlyDictionary<string, bool> Conditions,
        EncounterVoiceCondition EventFlags = EncounterVoiceCondition.None);

    internal IReadOnlyList<Entry> Entries
    {
        get;
    }

    internal EncounterVoiceTable(byte[] voiceTableBytes)
    {
        var expandedEntries = new List<Entry>();
        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(TableCodePage)!;
        string text = encoding.GetString(voiceTableBytes);
        using var reader = new StringReader(text);
        _ = reader.ReadLine();
        int sourceRecord = 0;
        while (reader.ReadLine() is { } line)
        {
            var rowFields = line.Split('\t', StringSplitOptions.TrimEntries);
            if (rowFields.Length < MinimumColumnCount || !int.TryParse(rowFields[1], out int voiceRowId) || rowFields[2] is "" or "-")
            {
                continue;
            }

            var kinds = Enumerable.Range(0, Kinds.Length)
                .Where(
                    voiceKindIndex => rowFields[0].Contains(Kinds[voiceKindIndex], StringComparison.Ordinal))
                .ToArray();
            if (kinds.Length == 0)
            {
                continue;
            }

            int variants = int.TryParse(
                rowFields[3],
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out int parsedVariantCount) ? parsedVariantCount : 0;
            if (variants is < 0 or > MaximumVariants)
            {
                throw new InvalidDataException("Original voice variant count is invalid.");
            }

            EncounterVoiceCondition? nativeConditions = null;
            if (rowFields[14] != "-")
            {
                nativeConditions = EncounterVoiceCondition.None;
                foreach (var condition in ConditionNames)
                {
                    if (rowFields[14].Contains(condition.Value, StringComparison.Ordinal))
                    {
                        nativeConditions |= condition.Key;
                    }
                }
            }

            foreach (int voiceKindCode in kinds)
            {
                for (int variantIndex = 0; variantIndex < Math.Max(1, variants); variantIndex++)
                {
                    global::System.Collections.Generic.List<global::EncounterVoiceTable.Entry> expandedVoiceEntries = expandedEntries;
                    int entryVoiceRowId = voiceRowId;
                    string variantVoiceStem;
                    if (variants == 0)
                    {
                        variantVoiceStem = rowFields[2];
                    }
                    else
                    {
                        FormattableString stem = $"{rowFields[2]}_{variantIndex:00}";
                        variantVoiceStem = FormattableString.Invariant(stem);
                    }
                    int entryVoiceKindCode = voiceKindCode;
                    bool loopVoice = rowFields[4] == "1";
                    int allowedPartMask = rowFields[5] == "-" ? -1 : Parts(rowFields[5]);
                    int priorityRank = 0;
                    if (rowFields[6].Length != 0)
                    {
                        int priorityIndex = "FEDCBA".IndexOf(rowFields[6][0]);
                        priorityRank = Math.Max(0, priorityIndex);
                    }
                    bool allowEqualPriorityInterrupt = rowFields[6].Contains('+');
                    int kissRequirement = ParseOptionalRequirement(rowFields[7]);
                    int publicSpaceRequirement = ParseOptionalRequirement(rowFields[8]);
                    int preferenceRequirement = ParseOptionalRequirement(rowFields[9]);
                    int expressionRequirement = ParseOptionalRequirement(rowFields[10]);
                    int unwillingRequirement = ParseOptionalRequirement(rowFields[11]);
                    int requiredSpeedClass = rowFields[12] switch
                    {
                        "遅" => (int)EncounterVoiceSpeed.Slow,
                        "中" => (int)EncounterVoiceSpeed.Medium,
                        "速" => (int)EncounterVoiceSpeed.Fast,
                        _ => (int)EncounterVoiceSpeed.Any
                    };
                    bool playOnce = rowFields[13] == "1";
                    string[] conditionNames = rowFields[14] == "-" ? [] : rowFields[14].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    global::EncounterVoiceTable.Entry expandedVoiceEntry = new(
                        entryVoiceRowId,
                        variantVoiceStem,
                        entryVoiceKindCode,
                        loopVoice,
                        allowedPartMask,
                        priorityRank,
                        allowEqualPriorityInterrupt,
                        kissRequirement,
                        publicSpaceRequirement,
                        preferenceRequirement,
                        expressionRequirement,
                        unwillingRequirement,
                        requiredSpeedClass,
                        playOnce,
                        conditionNames)
                    {
                        SourceRecord = sourceRecord + variantIndex,
                        NativeConditions = nativeConditions,
                    };
                    expandedVoiceEntries.Add(expandedVoiceEntry);
                }
            }
            sourceRecord += Math.Max(1, variants);
        }
        Entries = expandedEntries;
    }

    internal Entry? Select(
        int voiceKindCode,
        Context context,
        ISet<int> played,
        Entry? previousVoiceEntry,
        Func<int> draw)
    {
        var matches = Entries.Where(
            candidateEntry => candidateEntry.Kind == voiceKindCode && GetTier(candidateEntry, context, played) != SelectionTier.Ineligible).ToArray();
        if (matches.Length == 0)
        {
            return null;
        }

        var tier = matches.Max(
            candidateEntry => GetTier(candidateEntry, context, played));
        matches = matches.Where(
            candidateEntry => GetTier(candidateEntry, context, played) == tier).ToArray();
        // 49AE40 avoids the current expanded record if another candidate is available.
        if (matches.Length > 1 && previousVoiceEntry is { SourceRecord: >= 0 })
        {
            matches = matches.Where(
                candidateEntry => candidateEntry.SourceRecord != previousVoiceEntry.SourceRecord).ToArray();
        }

        return matches[(int)((uint)draw() % (uint)matches.Length)];
    }

    internal static SelectionTier GetTier(Entry entry, Context context, ISet<int> played)
    {
        bool matchesOrdinaryRequirements = (entry.PartMask == -1 || (entry.PartMask & context.PartMask) != 0) &&
        Match(entry.Kiss, context.Kiss) && Match(entry.PublicSpace, context.PublicSpace) &&
        Match(entry.Preference, context.Preference) && Match(entry.Expression, context.Expression) &&
        Match(entry.Unwilling, context.Unwilling) && (entry.Speed == (int)EncounterVoiceSpeed.Any || entry.Speed == context.Speed) &&
        (!entry.Once || !played.Contains(entry.SourceRecord));
        if (!matchesOrdinaryRequirements)
        {
            return SelectionTier.Ineligible;
        }

        var baseTier = entry.Once ? SelectionTier.Once : SelectionTier.Ordinary;
        if (entry.NativeConditions is not { } required)
        {
            return baseTier;
        }

        // Native event flags are sign-extended from a word before mask overlap.
        int signExtendedEventFlags = unchecked((short)context.EventFlags);
        if (((int)required & signExtendedEventFlags) != 0)
        {
            return SelectionTier.Once;
        }

        foreach (var condition in ConditionNames)
        {
            if ((required & condition.Key) == EncounterVoiceCondition.None || condition.Key == EncounterVoiceCondition.SimultaneousClimax)
            {
                continue;
            }

            if (condition.Key == EncounterVoiceCondition.ExpressionEvent || !context.Conditions.TryGetValue(condition.Value, out bool conditionSatisfied) || !conditionSatisfied)
            {
                return SelectionTier.Ineligible;
            }
        }

        // 49BA94 compares signed SI; bit 0x20 and high flags never accumulate.
        int accumulated = unchecked((short)((int)required & AccumulatedConditionBits));

        return accumulated == (int)required ? SelectionTier.Conditional : baseTier;
    }

    internal static int Parts(string text)
    {
        const string order = "膣尻舐咥撫相喘チ";
        int partMask = 0;
        for (int bit = 0; bit < order.Length; bit++)
        {
            if (text.Contains(order[bit]))
            {
                partMask |= 1 << bit;
            }
        }

        return partMask;
    }

    // 49B590 uses <1, 1..2.5 and >2.5 (float at 73656C).
    internal static int SpeedClass(float speed)
    {
        return speed < MinimumMediumSpeed ? (int)EncounterVoiceSpeed.Slow : speed <= MaximumMediumSpeed ? (int)EncounterVoiceSpeed.Medium : (int)EncounterVoiceSpeed.Fast;
    }

    private static int ParseOptionalRequirement(string text)
    {
        return int.TryParse(text, out int parsedRequirement) ? parsedRequirement : (int)OptionalFlag.Unspecified;
    }

    private static bool Match(int expected, bool? actualValue)
    {
        return expected == (int)OptionalFlag.Unspecified || actualValue.HasValue && (expected != (int)OptionalFlag.Disabled) == actualValue.Value;
    }
}
