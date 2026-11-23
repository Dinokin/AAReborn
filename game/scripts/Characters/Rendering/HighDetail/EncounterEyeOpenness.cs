using System.Globalization;
using AAReborn.AssetLoading;
using AAReborn.Audio.Encounter;
using AAReborn.Content.Original;
using AAReborn.Gameplay.AI;

namespace AAReborn.Characters.Rendering.HighDetail;

internal enum EncounterEyeTiming
{
    Slow = (int)EncounterVoiceSpeed.Slow,
    Medium = (int)EncounterVoiceSpeed.Medium,
    Fast = (int)EncounterVoiceSpeed.Fast,
    BeforeClimax,
    Climax,
    Completion,
    Recovery
}

internal enum EncounterEyeCondition
{
    Neutral = 0,
    Pain = 1,
    Embarrassed = 2,
    Aroused = 3,
    PartnerReceiving = 4,
    Receiving = 5,
    PreferredExpression = 6
}

internal sealed class EncounterEyeOpenness
{
    internal const int Maximum = 9;
    private const int ConditionsPerRatio = 24;
    private const int WeightColumns = Maximum + 1;
    private const int TimingColumn = 1;
    private const int PrimaryEyeColumn = 2;
    private const int PartnerEyeColumn = 4;
    private const string IntroMotion = "h_intro_";

    private readonly record struct EyeChoices(int Primary, int Partner)
    {
        internal int ForRole(bool primary)
        {
            return primary ? Primary : Partner;
        }
    }

    private readonly record struct PositionTiming(string Motion, EncounterEyeTiming Timing);
    private readonly Dictionary<int, EyeChoices> _intro = [];
    private readonly Dictionary<PositionTiming, EyeChoices> _positions = [];
    private readonly int[][] _weights;

    internal EncounterEyeOpenness()
    {
        foreach (var row in OriginalEncounterCatalog.ReadRows("H_EyeNeck_Intro.lst", Assets.Instance.ReadMember))
        {
            if (row.Length > PartnerEyeColumn && row[0] == IntroMotion)
                _intro.TryAdd(ReadInteger(row[TimingColumn]), ReadEyeChoices(row));
        }

        foreach (var row in OriginalEncounterCatalog.ReadRows("H_EyeNeck_Act.lst", Assets.Instance.ReadMember).Concat(OriginalEncounterCatalog.ReadRows("H_EyeNeck_Xtc.lst", Assets.Instance.ReadMember)))
        {
            if (row.Length <= PartnerEyeColumn)
                continue;

            var timing = row[TimingColumn] switch
            {
                "低速" => EncounterEyeTiming.Slow,
                "中速" => EncounterEyeTiming.Medium,
                "高速" => EncounterEyeTiming.Fast,
                "SP" => EncounterEyeTiming.BeforeClimax,
                "絶頂" => EncounterEyeTiming.Climax,
                "ビクン" => EncounterEyeTiming.Completion,
                "脱力" => EncounterEyeTiming.Recovery,
                _ => throw new InvalidDataException($"Unknown original encounter eye timing '{row[TimingColumn]}'.")
            };
            _positions.TryAdd(new(row[0], timing), ReadEyeChoices(row));
        }

        _weights = OriginalEncounterCatalog.ReadRows("H_EyeOpenRatio.lst", Assets.Instance.ReadMember)
            .Where(row => row.Length >= WeightColumns)
            .Select(ReadWeights)
            .ToArray();
    }

    internal int? IntroLimit(int motionSlot, bool primary)
    {
        return _intro.TryGetValue(motionSlot, out var eyes) ? eyes.ForRole(primary) : null;
    }

    internal int? SelectLimit(string motion, EncounterEyeTiming timing, bool primary, EncounterEyeCondition condition)
    {
        if (!_positions.TryGetValue(new(motion, timing), out var choices))
            return null;

        int ratioRow = choices.ForRole(primary) * ConditionsPerRatio + (int)condition;
        if ((uint)ratioRow >= (uint)_weights.Length)
            return null;

        // 0x4901D0 draws over positive weights and 0x490150 subtracts the selected closure from nine.
        var weights = _weights[ratioRow];
        int total = weights.Sum(weight => Math.Max(weight, 0));
        if (total == 0)
            return Maximum;

        int draw = CampusRandom.Draw() % total;
        for (int closure = 0; closure < weights.Length; closure++)
        {
            draw -= Math.Max(weights[closure], 0);
            if (draw < 0)
                return Maximum - closure;
        }

        return Maximum;
    }

    private static EyeChoices ReadEyeChoices(string[] row)
    {
        return new(ReadInteger(row[PrimaryEyeColumn]), ReadInteger(row[PartnerEyeColumn]));
    }

    private static int[] ReadWeights(string[] row)
    {
        return row.Take(WeightColumns).Select(ReadInteger).ToArray();
    }

    private static int ReadInteger(string field)
    {
        return int.Parse(field, CultureInfo.InvariantCulture);
    }
}
