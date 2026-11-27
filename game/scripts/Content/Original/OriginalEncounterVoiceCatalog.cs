using System.Globalization;
using System.Text;
using AAReborn.Audio.Encounter;
using Entry = AAReborn.Audio.Encounter.EncounterVoiceTable.Entry;

namespace AAReborn.Content.Original;

internal static class OriginalEncounterVoiceCatalog
{
    private const int TableCodePage = 932;
    private const int MinimumColumnCount = 15;
    private const int MaximumVariants = 1000;
    // UTF-16 native type array 7274B0; parsed by 499110, selected by 49AE40.
    private static readonly string[] Kinds = ["呼吸", "自後", "相後", "挿入", "行為", "相前", "自前", "両前", "相絶", "自絶", "両絶", "精浴", "嗜好", "好間"];
    internal static readonly Dictionary<EncounterVoiceCondition, string> ConditionNames = new()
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
    internal static IReadOnlyList<Entry> Read(byte[] voiceTableBytes)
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
                continue;

            var kinds = Enumerable.Range(0, Kinds.Length)
                .Where(voiceKindIndex => rowFields[0].Contains(Kinds[voiceKindIndex], StringComparison.Ordinal))
                .ToArray();
            if (kinds.Length == 0)
                continue;

            int variants = int.TryParse(rowFields[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedVariantCount) ? parsedVariantCount : 0;
            if (variants is < 0 or > MaximumVariants)
                throw new InvalidDataException("Original voice variant count is invalid.");

            EncounterVoiceCondition? nativeConditions = null;
            if (rowFields[14] != "-")
            {
                nativeConditions = EncounterVoiceCondition.None;
                foreach (var condition in ConditionNames)
                {
                    if (rowFields[14].Contains(condition.Value, StringComparison.Ordinal))
                        nativeConditions |= condition.Key;
                }
            }

            foreach (int voiceKindCode in kinds)
            {
                for (int variantIndex = 0; variantIndex < Math.Max(1, variants); variantIndex++)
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
                    bool loopVoice = rowFields[4] == "1";
                    int allowedPartMask = rowFields[5] == "-" ? -1 : EncounterStyle.PartsMask(rowFields[5]);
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
                    Entry expandedVoiceEntry = new(voiceRowId, variantVoiceStem, voiceKindCode, loopVoice, allowedPartMask, priorityRank, allowEqualPriorityInterrupt,
                        kissRequirement, publicSpaceRequirement, preferenceRequirement, expressionRequirement, unwillingRequirement, requiredSpeedClass, playOnce, conditionNames)
                    {
                        SourceRecord = sourceRecord + variantIndex,
                        NativeConditions = nativeConditions,
                        IsVariant = variants != 0,
                    };
                    expandedEntries.Add(expandedVoiceEntry);
                }
            }
            sourceRecord += Math.Max(1, variants);
        }
        return expandedEntries;
    }

    private static int ParseOptionalRequirement(string text)
    {
        return int.TryParse(text, out int parsedRequirement) ? parsedRequirement : -1;
    }

}
