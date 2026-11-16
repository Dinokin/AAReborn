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

    internal EncounterVoiceTable(byte[] bytes)
    {
        var entries = new List<Entry>();
        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(TableCodePage)!;
        string text = encoding.GetString(bytes);
        using var reader = new StringReader(text);
        _ = reader.ReadLine();
        int sourceRecord = 0;
        while (reader.ReadLine() is { } line)
        {
            var row = line.Split('\t', StringSplitOptions.TrimEntries);
            if (row.Length < MinimumColumnCount || !int.TryParse(row[1], out int id) || row[2] is "" or "-")
            {
                continue;
            }

            var kinds = Enumerable.Range(0, Kinds.Length)
                .Where(
                    index => row[0].Contains(Kinds[index], StringComparison.Ordinal))
                .ToArray();
            if (kinds.Length == 0)
            {
                continue;
            }

            int variants = int.TryParse(
                row[3],
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out int count) ? count : 0;
            if (variants is < 0 or > MaximumVariants)
            {
                throw new InvalidDataException("Original voice variant count is invalid.");
            }

            EncounterVoiceCondition? nativeConditions = null;
            if (row[14] != "-")
            {
                nativeConditions = EncounterVoiceCondition.None;
                foreach (var condition in ConditionNames)
                {
                    if (row[14].Contains(condition.Value, StringComparison.Ordinal))
                    {
                        nativeConditions |= condition.Key;
                    }
                }
            }

            foreach (int kind in kinds)
            {
                for (int index = 0; index < Math.Max(1, variants); index++)
                {
                    global::System.Collections.Generic.List<global::EncounterVoiceTable.Entry> receiverEntries = entries;
                    int computedId3 = id;
                    string computedStem;
                    if (variants == 0)
                    {
                        computedStem = row[2];
                    }
                    else
                    {
                        FormattableString stem = $"{row[2]}_{index:00}";
                        computedStem = FormattableString.Invariant(stem);
                    }
                    int computedKind2 = kind;
                    bool computedLoop2 = row[4] == "1";
                    int computedPartMask2 = row[5] == "-" ? -1 : Parts(row[5]);
                    int computedPriority = 0;
                    if (row[6].Length != 0)
                    {
                        int priorityIndex = "FEDCBA".IndexOf(row[6][0]);
                        computedPriority = Math.Max(0, priorityIndex);
                    }
                    bool computedEqualPriorityInterrupt = row[6].Contains('+');
                    int computedKiss2 = Flag(row[7]);
                    int computedPublicSpace = Flag(row[8]);
                    int computedPreference = Flag(row[9]);
                    int computedExpression = Flag(row[10]);
                    int computedUnwilling = Flag(row[11]);
                    int computedSpeed2 = row[12] switch
                    {
                        "遅" => (int)EncounterVoiceSpeed.Slow,
                        "中" => (int)EncounterVoiceSpeed.Medium,
                        "速" => (int)EncounterVoiceSpeed.Fast,
                        _ => (int)EncounterVoiceSpeed.Any
                    };
                    bool computedOnce = row[13] == "1";
                    string[] computedConditions = row[14] == "-" ? [] : row[14].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    global::EncounterVoiceTable.Entry computedItem = new(
                        computedId3,
                        computedStem,
                        computedKind2,
                        computedLoop2,
                        computedPartMask2,
                        computedPriority,
                        computedEqualPriorityInterrupt,
                        computedKiss2,
                        computedPublicSpace,
                        computedPreference,
                        computedExpression,
                        computedUnwilling,
                        computedSpeed2,
                        computedOnce,
                        computedConditions)
                    {
                        SourceRecord = sourceRecord + index,
                        NativeConditions = nativeConditions,
                    };
                    receiverEntries.Add(computedItem);
                }
            }
            sourceRecord += Math.Max(1, variants);
        }
        Entries = entries;
    }

    internal Entry? Select(
        int kind,
        Context context,
        ISet<int> played,
        Entry? previous,
        Func<int> draw)
    {
        var matches = Entries.Where(
            entry => entry.Kind == kind && GetTier(entry, context, played) != SelectionTier.Ineligible).ToArray();
        if (matches.Length == 0)
        {
            return null;
        }

        var tier = matches.Max(
            entry => GetTier(entry, context, played));
        matches = matches.Where(
            entry => GetTier(entry, context, played) == tier).ToArray();
        // 49AE40 avoids the current expanded record if another candidate is available.
        if (matches.Length > 1 && previous is { SourceRecord: >= 0 })
        {
            matches = matches.Where(
                entry => entry.SourceRecord != previous.SourceRecord).ToArray();
        }

        return matches[(int)((uint)draw() % (uint)matches.Length)];
    }

    internal static SelectionTier GetTier(Entry entry, Context state, ISet<int> played)
    {
        bool ordinary = (entry.PartMask == -1 || (entry.PartMask & state.PartMask) != 0) &&
        Match(entry.Kiss, state.Kiss) && Match(entry.PublicSpace, state.PublicSpace) &&
        Match(entry.Preference, state.Preference) && Match(entry.Expression, state.Expression) &&
        Match(entry.Unwilling, state.Unwilling) && (entry.Speed == (int)EncounterVoiceSpeed.Any || entry.Speed == state.Speed) &&
        (!entry.Once || !played.Contains(entry.SourceRecord));
        if (!ordinary)
        {
            return SelectionTier.Ineligible;
        }

        var baseTier = entry.Once ? SelectionTier.Once : SelectionTier.Ordinary;
        if (entry.NativeConditions is not { } required)
        {
            return baseTier;
        }

        // Native event flags are sign-extended from a word before mask overlap.
        int eventFlags = unchecked((short)state.EventFlags);
        if (((int)required & eventFlags) != 0)
        {
            return SelectionTier.Once;
        }

        foreach (var condition in ConditionNames)
        {
            if ((required & condition.Key) == EncounterVoiceCondition.None || condition.Key == EncounterVoiceCondition.SimultaneousClimax)
            {
                continue;
            }

            if (condition.Key == EncounterVoiceCondition.ExpressionEvent || !state.Conditions.TryGetValue(condition.Value, out bool value) || !value)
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
        int flags = 0;
        for (int bit = 0; bit < order.Length; bit++)
        {
            if (text.Contains(order[bit]))
            {
                flags |= 1 << bit;
            }
        }

        return flags;
    }

    // 49B590 uses <1, 1..2.5 and >2.5 (float at 73656C).
    internal static int SpeedClass(float speed)
    {
        return speed < MinimumMediumSpeed ? (int)EncounterVoiceSpeed.Slow : speed <= MaximumMediumSpeed ? (int)EncounterVoiceSpeed.Medium : (int)EncounterVoiceSpeed.Fast;
    }

    private static int Flag(string text)
    {
        return int.TryParse(text, out int flag) ? flag : (int)OptionalFlag.Unspecified;
    }

    private static bool Match(int expected, bool? value)
    {
        return expected == (int)OptionalFlag.Unspecified || value.HasValue && (expected != (int)OptionalFlag.Disabled) == value.Value;
    }
}
