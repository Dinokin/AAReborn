using System.Globalization;
using AAReborn.Formats.Original;

namespace AAReborn.Content.Original;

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
    Expression = 64,
}

internal sealed class OriginalEncounterExpressions
{
    private const int StateColumnCount = 12;
    private const int VoiceColumnCount = 10;
    private const int TimedMouthColumn = 3;
    private const int IrisScaleColumn = 8;
    private static readonly string[] States = ["-", "導入", "挿入", "行為", "イキソウ", "イカセソウ", "イク", "中出しされ", "口出しされ", "クールダウン", "外出し待機", "外出しヒット"];
    private static readonly string[] Actions = ["-", "キス", "舐め", "咥え", "愛撫"];
    private static readonly string[] Conditions = ["快感", "喜び", "恋人", "我慢", "イヤ", "苦痛", "アヘ"];
    internal sealed record FaceEntry(int Eyes, int Mouth, int Brow, float MouthMaximum)
    {
        internal bool TimedMouth
        {
            get; init;
        }
        internal bool NarrowEyes
        {
            get; init;
        }
        internal float MouthMinimum
        {
            get; init;
        }
        internal float MouthWidthMinimum
        {
            get; init;
        }
        internal float MouthWidthMaximum
        {
            get; init;
        }
    }

    private readonly Dictionary<(int State, int Action), Dictionary<EncounterExpressionCondition, List<FaceEntry>>> _stateFaces = [];
    internal readonly Dictionary<int, List<FaceEntry>> VoiceFaces = [];

    internal OriginalEncounterExpressions(byte[] states, byte[] voices)
    {
        foreach (var stateRow in OriginalTableFormat.ReadEncounterRows(states))
        {
            if (stateRow.Length < StateColumnCount)
                continue;

            int stateIndex = Array.IndexOf(States, stateRow[0]);
            int actionIndex = Array.IndexOf(Actions, stateRow[1]);
            if (stateIndex < 0 || actionIndex < 0)
                continue;

            var conditions = EncounterExpressionCondition.None;
            for (int conditionIndex = 0; conditionIndex < Conditions.Length; conditionIndex++)
            {
                if (stateRow[2].Contains(Conditions[conditionIndex], StringComparison.Ordinal))
                    conditions |= (EncounterExpressionCondition)(1 << conditionIndex);
            }
            var key = (stateIndex, actionIndex);
            if (!_stateFaces.TryGetValue(key, out var byCondition))
                _stateFaces.Add(key, byCondition = []);

            if (!byCondition.TryGetValue(conditions, out var faces))
                byCondition.Add(conditions, faces = []);

            faces.Add(ReadFace(stateRow, 3));
        }
        foreach (var voiceRow in OriginalTableFormat.ReadEncounterRows(voices))
        {
            if (voiceRow.Length < VoiceColumnCount || !int.TryParse(voiceRow[0], out int voiceId))
                continue;

            if (!VoiceFaces.TryGetValue(voiceId, out var faces))
                VoiceFaces.Add(voiceId, faces = []);

            faces.Add(ReadFace(voiceRow, 1));
        }
    }

    internal List<FaceEntry>? StateFaces(int state, int action, EncounterExpressionCondition conditions)
    {
        if (!_stateFaces.TryGetValue((state, action), out var byCondition))
            return null;

        List<FaceEntry>? selected = null;
        var highest = EncounterExpressionCondition.None;
        foreach (var (required, faces) in byCondition)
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
        int brow = int.Parse(faceRow[firstFaceColumn], CultureInfo.InvariantCulture);
        int eyes = int.Parse(faceRow[firstFaceColumn + 1], CultureInfo.InvariantCulture);
        int mouth = int.Parse(faceRow[firstFaceColumn + 2], CultureInfo.InvariantCulture);
        bool timedMouth = faceRow[firstFaceColumn + TimedMouthColumn] == "1";
        float minimumMouthOpenness = float.Parse(faceRow[firstFaceColumn + 4], CultureInfo.InvariantCulture);
        float maximumMouthOpenness = float.Parse(faceRow[firstFaceColumn + 5], CultureInfo.InvariantCulture);
        float minimumWidth = float.Parse(faceRow[firstFaceColumn + 6], CultureInfo.InvariantCulture);
        float maximumWidth = float.Parse(faceRow[firstFaceColumn + 7], CultureInfo.InvariantCulture);
        // 0x48C482 and 0x48CA45 pass the doubled low byte to the iris scale setter.
        bool narrowEyes = int.TryParse(faceRow[firstFaceColumn + IrisScaleColumn], NumberStyles.Integer, CultureInfo.InvariantCulture, out int irisScale) && unchecked((byte)(irisScale << 1)) != 0;

        return new(eyes, mouth, brow, maximumMouthOpenness)
        {
            TimedMouth = timedMouth,
            NarrowEyes = narrowEyes,
            MouthMinimum = minimumMouthOpenness,
            MouthWidthMinimum = minimumWidth,
            MouthWidthMaximum = maximumWidth
        };
    }
}
