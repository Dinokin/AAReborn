using System.Globalization;
using AAReborn.AssetLoading;
using AAReborn.Formats.Original;
using AAReborn.Gameplay.Encounters;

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
    FemalePair = 0x400000
}

internal sealed record EncounterVoiceEntry(int Id, string Stem, int Kind, bool Loop, int PartMask, int Priority, bool EqualPriorityInterrupt, int Kiss, int PublicSpace, int Preference, int Expression, int Unwilling, int Speed, bool Once)
{
    internal int SourceRecord { get; init; } = -1;

    internal EncounterVoiceCondition? NativeConditions { get; init; }

    internal bool IsVariant { get; init; }
}

internal static class OriginalEncounterVoiceCatalog
{
    private const int MinimumColumnCount = 15;

    private const int MaximumVariants = 1000;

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
        [EncounterVoiceCondition.FemalePair] = "女同士"
    };

    internal static IReadOnlyList<EncounterVoiceEntry>? Load() => Assets.Instance.ReadMember(OriginalTableFiles.Encounters, "H_Voice.lst") is { } table ? Read(table) : null;

    private static IReadOnlyList<EncounterVoiceEntry> Read(byte[] voiceTableBytes)
    {
        var expandedEntries = new List<EncounterVoiceEntry>();
        var sourceRecord = 0;
        Span<int> kinds = stackalloc int[Kinds.Length];

        foreach (string[] rowFields in OriginalTableFormat.ReadEncounterRows(voiceTableBytes).Skip(1))
        {
            if (rowFields.Length < MinimumColumnCount || !int.TryParse(rowFields[1], out int voiceRowId) || rowFields[2] is "" or "-")
                continue;

            var kindCount = 0;

            for (var kind = 0; kind < Kinds.Length; kind++)
            {
                if (rowFields[0].Contains(Kinds[kind], StringComparison.Ordinal))
                    kinds[kindCount++] = kind;
            }

            if (kindCount == 0)
                continue;

            int variants = int.TryParse(rowFields[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedVariantCount) ? parsedVariantCount : 0;

            if (variants is < 0 or > MaximumVariants)
                throw new InvalidDataException("Original voice variant count is invalid.");

            EncounterVoiceCondition? nativeConditions = null;

            if (rowFields[14] != "-")
            {
                nativeConditions = EncounterVoiceCondition.None;

                foreach (KeyValuePair<EncounterVoiceCondition, string> condition in ConditionNames)
                {
                    if (rowFields[14].Contains(condition.Value, StringComparison.Ordinal))
                        nativeConditions |= condition.Key;
                }
            }

            bool loopVoice = rowFields[4] == "1";
            int allowedPartMask = ParseOptionalPartMask(rowFields[5]);
            int priorityRank = rowFields[6].Length == 0 ? 0 : Math.Max(0, "FEDCBA".IndexOf(rowFields[6][0]));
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
            int expandedCount = Math.Max(1, variants);

            foreach (int voiceKindCode in kinds[..kindCount])
            {
                for (var variantIndex = 0; variantIndex < expandedCount; variantIndex++)
                {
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

                    EncounterVoiceEntry expandedVoiceEntry = new(voiceRowId, variantVoiceStem, voiceKindCode, loopVoice, allowedPartMask, priorityRank, allowEqualPriorityInterrupt, kissRequirement, publicSpaceRequirement, preferenceRequirement, expressionRequirement, unwillingRequirement, requiredSpeedClass, playOnce)
                    {
                        SourceRecord = sourceRecord + variantIndex,
                        NativeConditions = nativeConditions,
                        IsVariant = variants != 0
                    };

                    expandedEntries.Add(expandedVoiceEntry);
                }
            }

            sourceRecord += expandedCount;
        }

        return expandedEntries;
    }

    internal static int ParseOptionalPartMask(string field) => field == "-" ? -1 : EncounterStyle.PartsMask(field);

    internal static int ParseOptionalRequirement(string field) => int.TryParse(field, out int requirement) ? requirement : -1;
}