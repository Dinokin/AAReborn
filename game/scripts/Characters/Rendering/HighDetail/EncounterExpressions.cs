using System.Globalization;
using System.Text;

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
    OutsideHit = 11,
}

internal enum EncounterExpressionAction
{
    None = 0,
    Kiss = 1,
    Lick = 2,
    Oral = 3,
    Caress = 4,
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
    Expression = 64,
}

internal sealed class EncounterExpressions
{
    private const int TableCodePage = 932;
    private const int StateColumnCount = 12;
    private const int VoiceColumnCount = 10;
    private const float MaximumOpenness = 9;
    private static readonly string[] States = ["-", "導入", "挿入", "行為", "イキソウ", "イカセソウ", "イク", "中出しされ", "口出しされ", "クールダウン", "外出し待機", "外出しヒット"];
    private static readonly string[] Actions = ["-", "キス", "舐め", "咥え", "愛撫"];
    private static readonly string[] Conditions = ["快感", "喜び", "恋人", "我慢", "イヤ", "苦痛", "アヘ"];
    private sealed record StateEntry(int State, int Action, EncounterExpressionCondition Conditions, CharacterFaceExpression Face);
    private sealed record VoiceEntry(int VoiceId, CharacterFaceExpression Face);
    private readonly List<StateEntry> _states = [];
    private readonly List<VoiceEntry> _voices = [];

    internal EncounterExpressions(byte[] states, byte[] voices)
    {
        foreach (var stateRow in Rows(states))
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
            var face = ReadFace(stateRow, 3);
            _states.Add(new(stateIndex, actionIndex, conditions, face));
        }
        foreach (var voiceRow in Rows(voices))
        {
            if (voiceRow.Length < VoiceColumnCount || !int.TryParse(voiceRow[0], out int voiceId))
                continue;

            var face = ReadFace(voiceRow, 1);
            _voices.Add(new(voiceId, face));
        }
    }

    internal CharacterFaceExpression? SelectState(EncounterExpressionState state, EncounterExpressionAction action, EncounterExpressionCondition conditions)
    {
        var candidates = _states.Where(
            stateEntry => stateEntry.State == (int)state && stateEntry.Action == (int)action && (stateEntry.Conditions & conditions) == stateEntry.Conditions).ToArray();
        if (candidates.Length == 0)
        {
            candidates = _states.Where(
                stateEntry => stateEntry.State == (int)state && stateEntry.Action == (int)EncounterExpressionAction.None && (stateEntry.Conditions & conditions) == stateEntry.Conditions).ToArray();
        }
        if (candidates.Length == 0)
        {
            return null;
        }
        var selectedConditions = candidates.Max(
            stateEntry => stateEntry.Conditions);
        var matching = candidates.Where(
            stateEntry => stateEntry.Conditions == selectedConditions).ToArray();
        int selected = Random.Shared.Next(matching.Length);

        return matching[selected].Face;
    }

    internal CharacterFaceExpression? SelectVoice(int voiceId)
    {
        var matching = _voices.Where(
            voiceEntry => voiceEntry.VoiceId == voiceId).ToArray();
        if (matching.Length == 0)
            return null;

        int selected = Random.Shared.Next(matching.Length);

        return matching[selected].Face;
    }

    private static IEnumerable<string[]> Rows(byte[] tableBytes)
    {
        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(TableCodePage)!;
        string text = encoding.GetString(tableBytes);
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
            yield return line.Split('\t', StringSplitOptions.TrimEntries);
    }

    private static CharacterFaceExpression ReadFace(string[] faceRow, int firstFaceColumn)
    {
        int brow = int.Parse(faceRow[firstFaceColumn], CultureInfo.InvariantCulture);
        int eyes = int.Parse(faceRow[firstFaceColumn + 1], CultureInfo.InvariantCulture);
        int mouth = int.Parse(faceRow[firstFaceColumn + 2], CultureInfo.InvariantCulture);
        bool narrow = faceRow[firstFaceColumn + 3] == "1";
        float minimumMouthOpenness = float.Parse(faceRow[firstFaceColumn + 4], CultureInfo.InvariantCulture);
        float maximumMouthOpenness = float.Parse(faceRow[firstFaceColumn + 5], CultureInfo.InvariantCulture);
        float minimumWidth = float.Parse(faceRow[firstFaceColumn + 6], CultureInfo.InvariantCulture);
        float maximumWidth = float.Parse(faceRow[firstFaceColumn + 7], CultureInfo.InvariantCulture);
        bool highlights = faceRow[firstFaceColumn + 8] == "1";

        return new(
            eyes,
            MaximumOpenness,
            mouth,
            maximumMouthOpenness,
            false)
        {
            Brow = brow,
            NarrowEyes = narrow,
            MouthMinimum = minimumMouthOpenness,
            MouthWidthMinimum = minimumWidth,
            MouthWidthMaximum = maximumWidth,
            EyeHighlights = highlights,
        };
    }
}
