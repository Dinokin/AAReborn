using System.Globalization;
using AAReborn.AssetLoading;
using AAReborn.Formats.Original;

namespace AAReborn.Rendering.Characters.HighDetail.Encounter;

internal enum EncounterExpressionState
{
    Neutral = 0,
    Intro = 1,
    Insertion = 2,
    Action = 3,
    SelfBefore = 4,
    PartnerBefore = 5,
    Climax = 6,
    Internal = 7,
    Oral = 8,
    Recovery = 9,
    OutsideWait = 10,
    OutsideHit = 11
}

internal enum EncounterExpressionAction
{
    None = 0,
    Kiss = 1,
    Lick = 2,
    Oral = 3,
    Caress = 4
}

[Flags]
internal enum EncounterExpressionCondition
{
    None = 0,
    Preference = 1,
    Compatibility = 2,
    Lover = 4,
    Restraint = 8,
    Unwilling = 16,
    Pain = 32,
    Expression = 64
}

internal sealed class OriginalEncounterExpressions
{
    private const int StateColumnCount = 12;
    private const int VoiceColumnCount = 10;
    private const int TimedMouthColumn = 3;
    private const int IrisScaleColumn = 8;

    private static readonly string[] States =
    [
        "-",
        "導入",
        "挿入",
        "行為",
        "イキソウ",
        "イカセソウ",
        "イク",
        "中出しされ",
        "口出しされ",
        "クールダウン",
        "外出し待機",
        "外出しヒット"
    ];

    private static readonly string[] Actions =
    [
        "-",
        "キス",
        "舐め",
        "咥え",
        "愛撫"
    ];

    private static readonly string[] Conditions =
    [
        "快感",
        "喜び",
        "恋人",
        "我慢",
        "イヤ",
        "苦痛",
        "アヘ"
    ];

    internal readonly Dictionary<int, List<FaceEntry>> VoiceFaces = [];

    private readonly Dictionary<(int State, int Action), Dictionary<EncounterExpressionCondition, List<FaceEntry>>> _stateFaces = [];

    private OriginalEncounterExpressions(byte[] states, byte[] voices)
    {
        foreach (string[] stateRow in OriginalTableFormat.ReadEncounterRows(states))
        {
            if (stateRow.Length < StateColumnCount)
                continue;

            int stateIndex = Array.IndexOf(States, stateRow[0]);
            int actionIndex = Array.IndexOf(Actions, stateRow[1]);

            if (stateIndex < 0 || actionIndex < 0)
                continue;

            EncounterExpressionCondition conditions = EncounterExpressionCondition.None;

            for (var conditionIndex = 0; conditionIndex < Conditions.Length; conditionIndex++)
            {
                if (stateRow[2].Contains(Conditions[conditionIndex], StringComparison.Ordinal))
                    conditions |= (EncounterExpressionCondition)(1 << conditionIndex);
            }

            (int stateIndex, int actionIndex) key = (stateIndex, actionIndex);

            if (!_stateFaces.TryGetValue(key, out Dictionary<EncounterExpressionCondition, List<FaceEntry>>? byCondition))
                _stateFaces.Add(key, byCondition = []);

            if (!byCondition.TryGetValue(conditions, out List<FaceEntry>? faces))
                byCondition.Add(conditions, faces = []);

            faces.Add(ReadFace(stateRow, 3));
        }

        foreach (string[] voiceRow in OriginalTableFormat.ReadEncounterRows(voices))
        {
            if (voiceRow.Length < VoiceColumnCount || !int.TryParse(voiceRow[0], out int voiceId))
                continue;

            if (!VoiceFaces.TryGetValue(voiceId, out List<FaceEntry>? faces))
                VoiceFaces.Add(voiceId, faces = []);

            faces.Add(ReadFace(voiceRow, 1));
        }
    }

    internal static OriginalEncounterExpressions Load(int gender, bool includeVoices)
    {
        byte[] voices = includeVoices ? Assets.Instance.ReadMember(OriginalTableFiles.Encounters, "H_Expression_Voice.lst")! : [];
        byte[] states = Assets.Instance.ReadMember(OriginalTableFiles.Encounters, gender == 1 ? "H_Expression_State.lst" : "H_Expression_Male.lst")!;

        return new OriginalEncounterExpressions(states, voices);
    }

    internal List<FaceEntry>? StateFaces(EncounterExpressionState state, EncounterExpressionAction action, EncounterExpressionCondition conditions)
    {
        if (!_stateFaces.TryGetValue(((int)state, (int)action), out Dictionary<EncounterExpressionCondition, List<FaceEntry>>? byCondition))
            return null;

        List<FaceEntry>? selected = null;
        EncounterExpressionCondition highest = EncounterExpressionCondition.None;

        foreach ((EncounterExpressionCondition required, List<FaceEntry> faces) in byCondition)
        {
            if (required >= highest && (required & conditions) == required)
            {
                highest = required;
                selected = faces;
            }
        }

        return selected;
    }

    private static FaceEntry ReadFace(string[] faceRow, int firstFaceColumn)
    {
        var brow = int.Parse(faceRow[firstFaceColumn], CultureInfo.InvariantCulture);
        var eyes = int.Parse(faceRow[firstFaceColumn + 1], CultureInfo.InvariantCulture);
        var mouth = int.Parse(faceRow[firstFaceColumn + 2], CultureInfo.InvariantCulture);
        bool timedMouth = faceRow[firstFaceColumn + TimedMouthColumn] == "1";
        var minimumMouthOpenness = float.Parse(faceRow[firstFaceColumn + 4], CultureInfo.InvariantCulture);
        var maximumMouthOpenness = float.Parse(faceRow[firstFaceColumn + 5], CultureInfo.InvariantCulture);
        var minimumWidth = float.Parse(faceRow[firstFaceColumn + 6], CultureInfo.InvariantCulture);
        var maximumWidth = float.Parse(faceRow[firstFaceColumn + 7], CultureInfo.InvariantCulture);
        // 0x48C482 and 0x48CA45 pass the doubled low byte to the iris scale setter.
        bool narrowEyes = int.TryParse(faceRow[firstFaceColumn + IrisScaleColumn], NumberStyles.Integer, CultureInfo.InvariantCulture, out int irisScale) && unchecked((byte)(irisScale << 1)) != 0;

        return new FaceEntry(eyes, mouth, brow, maximumMouthOpenness)
        {
            TimedMouth = timedMouth,
            NarrowEyes = narrowEyes,
            MouthMinimum = minimumMouthOpenness,
            MouthWidthMinimum = minimumWidth,
            MouthWidthMaximum = maximumWidth
        };
    }

    internal sealed record FaceEntry(int Eyes, int Mouth, int Brow, float MouthMaximum)
    {
        internal bool TimedMouth { get; init; }

        internal bool NarrowEyes { get; init; }

        internal float MouthMinimum { get; init; }

        internal float MouthWidthMinimum { get; init; }

        internal float MouthWidthMaximum { get; init; }
    }
}