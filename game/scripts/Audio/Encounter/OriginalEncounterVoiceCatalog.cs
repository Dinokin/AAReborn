using System.Globalization;
using AAReborn.AssetLoading;
using AAReborn.Formats.Original;
using AAReborn.Gameplay.Encounters;

namespace AAReborn.Audio.Encounter;

internal static class OriginalEncounterVoiceCatalog
{
    private const int MinimumColumnCount = 15;

    private const int MaximumVariants = 1000;

    // UTF-16 native type array 7274B0; parsed by 499110, selected by 49AE40.
    private static readonly string[] Kinds =
    [
        "呼吸",
        "自後",
        "相後",
        "挿入",
        "行為",
        "相前",
        "自前",
        "両前",
        "相絶",
        "自絶",
        "両絶",
        "精浴",
        "嗜好",
        "好間"
    ];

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
            int allowedPartMask = OriginalEncounterVoiceFields.ParseOptionalPartMask(rowFields[5]);
            int priorityRank = rowFields[6].Length == 0 ? 0 : Math.Max(0, "FEDCBA".IndexOf(rowFields[6][0]));
            bool allowEqualPriorityInterrupt = rowFields[6].Contains('+');
            int kissRequirement = OriginalEncounterVoiceFields.ParseOptionalRequirement(rowFields[7]);
            int publicSpaceRequirement = OriginalEncounterVoiceFields.ParseOptionalRequirement(rowFields[8]);
            int preferenceRequirement = OriginalEncounterVoiceFields.ParseOptionalRequirement(rowFields[9]);
            int expressionRequirement = OriginalEncounterVoiceFields.ParseOptionalRequirement(rowFields[10]);
            int unwillingRequirement = OriginalEncounterVoiceFields.ParseOptionalRequirement(rowFields[11]);

            EncounterSpeedBand requiredSpeedClass = rowFields[12] switch
            {
                "遅" => EncounterSpeedBand.Slow,
                "中" => EncounterSpeedBand.Medium,
                "速" => EncounterSpeedBand.Fast,
                _ => EncounterSpeedBand.Any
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
}