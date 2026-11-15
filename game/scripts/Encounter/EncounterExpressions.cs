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
    private sealed record VoiceEntry(int Id, CharacterFaceExpression Face);
    private readonly List<StateEntry> _states = [];
    private readonly List<VoiceEntry> _voices = [];

    internal EncounterExpressions(byte[] states, byte[] voices)
    {
        foreach (var row in Rows(states))
        {
            if (row.Length < StateColumnCount)
                continue;

            int state = Array.IndexOf(States, row[0]);
            int action = Array.IndexOf(Actions, row[1]);
            if (state < 0 || action < 0)
                continue;

            var conditions = EncounterExpressionCondition.None;
            for (int index = 0; index < Conditions.Length; index++)
            {
                if (row[2].Contains(Conditions[index], StringComparison.Ordinal))
                    conditions |= (EncounterExpressionCondition)(1 << index);
            }
            var face = ReadFace(row, 3);
            _states.Add(new(state, action, conditions, face));
        }
        foreach (var row in Rows(voices))
        {
            if (row.Length < VoiceColumnCount || !int.TryParse(row[0], out int id))
                continue;

            var face = ReadFace(row, 1);
            _voices.Add(new(id, face));
        }
    }

    internal CharacterFaceExpression? SelectState(EncounterExpressionState state, EncounterExpressionAction action, EncounterExpressionCondition conditions)
    {
        var candidates = _states.Where(
            row => row.State == (int)state && row.Action == (int)action && (row.Conditions & conditions) == row.Conditions).ToArray();
        if (candidates.Length == 0)
        {
            candidates = _states.Where(
                row => row.State == (int)state && row.Action == (int)EncounterExpressionAction.None && (row.Conditions & conditions) == row.Conditions).ToArray();
        }
        if (candidates.Length == 0)
        {
            return null;
        }
        var selectedConditions = candidates.Max(
            row => row.Conditions);
        var matching = candidates.Where(
            row => row.Conditions == selectedConditions).ToArray();
        int selected = Random.Shared.Next(matching.Length);

        return matching[selected].Face;
    }

    internal CharacterFaceExpression? SelectVoice(int id)
    {
        var matching = _voices.Where(
            row => row.Id == id).ToArray();
        if (matching.Length == 0)
            return null;

        int selected = Random.Shared.Next(matching.Length);

        return matching[selected].Face;
    }

    private static IEnumerable<string[]> Rows(byte[] bytes)
    {
        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(TableCodePage)!;
        string text = encoding.GetString(bytes);
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
            yield return line.Split('\t', StringSplitOptions.TrimEntries);
    }

    private static CharacterFaceExpression ReadFace(string[] row, int first)
    {
        int brow = int.Parse(row[first], CultureInfo.InvariantCulture);
        int eyes = int.Parse(row[first + 1], CultureInfo.InvariantCulture);
        int mouth = int.Parse(row[first + 2], CultureInfo.InvariantCulture);
        bool narrow = row[first + 3] == "1";
        float minimum = float.Parse(row[first + 4], CultureInfo.InvariantCulture);
        float maximum = float.Parse(row[first + 5], CultureInfo.InvariantCulture);
        float minimumWidth = float.Parse(row[first + 6], CultureInfo.InvariantCulture);
        float maximumWidth = float.Parse(row[first + 7], CultureInfo.InvariantCulture);
        bool highlights = row[first + 8] == "1";

        return new(
            eyes,
            MaximumOpenness,
            mouth,
            maximum,
            false)
        {
            Brow = brow,
            NarrowEyes = narrow,
            MouthMinimum = minimum,
            MouthWidthMinimum = minimumWidth,
            MouthWidthMaximum = maximumWidth,
            EyeHighlights = highlights,
        };
    }
}
